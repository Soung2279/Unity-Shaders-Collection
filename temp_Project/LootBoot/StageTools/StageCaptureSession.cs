using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spine.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace Game.Editor.StageTools
{
    /// <summary>Owns only a preview scene and temporary render resources; never edits the source prefab.</summary>
    internal sealed class StageCaptureSession : IDisposable
    {
        internal sealed class Node
        {
            internal string path;
            internal Transform transform;
            internal StageCaptureNode rule;
            internal bool defaultVisible;
            internal bool defaultBounds;
            internal bool active;
            internal bool Visible => rule == null ? defaultVisible : rule.visible;
            internal bool IncludeBounds => rule == null ? defaultBounds : rule.includeBounds;
        }

        private PreviewRenderUtility preview;
        private GameObject root;
        private readonly Dictionary<Transform, Node> lookup = new Dictionary<Transform, Node>();
        private readonly Dictionary<Renderer, bool> rendererEnabled = new Dictionary<Renderer, bool>();
        private readonly Dictionary<Tilemap, Bounds> tileBounds = new Dictionary<Tilemap, Bounds>();
        private Renderer[] renderers;
        private Light2D globalLight;
        internal readonly List<Node> Nodes = new List<Node>();
        internal readonly List<string> Warnings = new List<string>();
        internal Bounds ContentBounds { get; private set; }
        internal bool HasBounds { get; private set; }
        internal string BackgroundSource { get; private set; }
        internal Color ResolvedBackground { get; private set; }
        private bool backgroundSampled;
        private SpriteRenderer sampledLand;
        private float sampledLight;
        private Color sampledBackground;
        private const string BackgroundWarning = "未找到可见且边缘基本纯色的 Land 底图，使用手动备用背景色。";

        internal StageCaptureSession(string assetPath, StageCaptureMap map, StageCaptureSettings settings)
        {
            try
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (source == null) throw new InvalidOperationException("无法加载地图预制体：" + assetPath);
                // Unknown edit-time behaviours can mutate shared assets in OnEnable. Refuse them before instantiation.
                foreach (var script in source.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (script == null) { Warnings.Add("预制体存在 Missing Script。"); continue; }
                    var type = script.GetType();
                    if (script is SkeletonAnimation) continue;
                    // Audited package callbacks only cache local tile data / register then unregister the clone.
                    if (type.FullName == "NavMeshPlus.Components.NavMeshModifierTilemap" || type.FullName == "NavMeshPlus.Components.NavMeshModifier") continue;
                    if (Attribute.IsDefined(type, typeof(ExecuteAlways), true) || Attribute.IsDefined(type, typeof(ExecuteInEditMode), true))
                        throw new InvalidOperationException("为保护项目，暂不执行未知编辑模式脚本：" + type.FullName + "。请为该类型添加专用截图适配。");
                }

                preview = new PreviewRenderUtility(true);
                var randomState = UnityEngine.Random.state;
                try
                {
                    UnityEngine.Random.InitState(settings.seed);
                    root = preview.InstantiatePrefabInScene(source);
                }
                finally { UnityEngine.Random.state = randomState; }
                root.name = source.name;
                root.hideFlags = HideFlags.HideAndDontSave;
                root.SetActive(true);
                foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (script != null) script.enabled = false;
                foreach (var camera in root.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
                foreach (var audio in root.GetComponentsInChildren<AudioSource>(true)) { audio.Stop(); audio.enabled = false; }
                foreach (var animator in root.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                foreach (var animation in root.GetComponentsInChildren<Animation>(true)) animation.enabled = false;

                BuildNodes(root.transform, "", map, true);
                Sample(settings);
                renderers = root.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in renderers)
                {
                    rendererEnabled[renderer] = renderer.enabled;
                    var tilemap = renderer.GetComponent<Tilemap>();
                    if (tilemap != null)
                    {
                        tilemap.CompressBounds(); // Clone only. Does not rewrite Tilemap data in the prefab.
                        tilemap.animationFrameRate = 0;
                        Bounds bounds;
                        if (TryTileBounds(tilemap, out bounds)) tileBounds[tilemap] = bounds;
                    }
                }
                var cameraData = preview.camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
                cameraData.renderPostProcessing = false;
                cameraData.volumeLayerMask = 0;
                cameraData.renderShadows = false;
                preview.camera.cameraType = CameraType.Game;
                preview.camera.enabled = false;
                preview.camera.orthographic = true;
                preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.allowHDR = false;
                preview.camera.allowMSAA = false;
                preview.camera.useOcclusionCulling = false;
                preview.camera.transparencySortMode = TransparencySortMode.CustomAxis;
                preview.camera.transparencySortAxis = Vector3.up;
                foreach (var light in preview.lights) light.enabled = false;
                var lightObject = new GameObject("StageCapture_GlobalLight");
                preview.AddSingleGO(lightObject);
                globalLight = lightObject.AddComponent<Light2D>();
                globalLight.lightType = Light2D.LightType.Global;
                globalLight.color = Color.white;
                var lightData = new SerializedObject(globalLight);
                var layers = lightData.FindProperty("m_ApplyToSortingLayers");
                if (layers != null)
                {
                    layers.arraySize = SortingLayer.layers.Length;
                    for (int i = 0; i < layers.arraySize; i++) layers.GetArrayElementAtIndex(i).intValue = SortingLayer.layers[i].id;
                    lightData.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (var light in root.GetComponentsInChildren<Light2D>(true)) light.enabled = false;
                Apply(settings);
            }
            catch { Dispose(); throw; }
        }

        private void BuildNodes(Transform transform, string path, StageCaptureMap map, bool parentActive)
        {
            bool active = parentActive && transform.gameObject.activeSelf;
            string name = transform.name;
            bool helper = name.Contains("点位") || name.Contains("出生点") || name == "玩家出生点" || transform.CompareTag("EditorOnly");
            bool particle = transform.GetComponent<ParticleSystem>() != null;
            var node = new Node
            {
                transform = transform, path = path, active = active,
                defaultVisible = !helper, defaultBounds = !helper && !particle && name != "Land",
                rule = map.nodes.Find(n => n.path == path)
            };
            Nodes.Add(node);
            lookup.Add(transform, node);
            for (int i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i);
                int ordinal = 0;
                for (int j = 0; j <= i; j++) if (transform.GetChild(j).name == child.name) ordinal++;
                string segment = child.name.Replace("~", "~0").Replace("/", "~1") + "[" + ordinal + "]";
                BuildNodes(child, string.IsNullOrEmpty(path) ? segment : path + "/" + segment, map, active);
            }
        }

        private bool Allowed(Transform transform, bool bounds)
        {
            while (transform != null && lookup.TryGetValue(transform, out var node))
            {
                if (!node.active || !node.Visible || (bounds && !node.IncludeBounds)) return false;
                transform = transform.parent;
            }
            return true;
        }

        internal void SetRule(Node node, StageCaptureMap map, bool visible, bool bounds)
        {
            if (node.rule == null)
            {
                node.rule = new StageCaptureNode { path = node.path };
                map.nodes.Add(node.rule);
            }
            node.rule.visible = visible;
            node.rule.includeBounds = bounds;
        }

        private void Sample(StageCaptureSettings settings)
        {
            float time = settings.sampleAnimations ? Mathf.Clamp(settings.sampleTime, 0, 60) : 0;
            foreach (var animator in root.GetComponentsInChildren<Animator>(true))
            {
                if (!settings.sampleAnimations || !animator.gameObject.activeInHierarchy || animator.runtimeAnimatorController == null) continue;
                // Sample clips without invoking state-machine behaviours or animation events.
                var clip = animator.runtimeAnimatorController.animationClips.FirstOrDefault();
                if (clip != null) clip.SampleAnimation(animator.gameObject, clip.isLooping && clip.length > 0 ? time % clip.length : Mathf.Min(time, clip.length));
                Warnings.Add("Animator 使用控制器首个 Clip 采样，不执行状态机：" + animator.name);
            }
            foreach (var skeleton in root.GetComponentsInChildren<SkeletonAnimation>(true))
            {
                if (!skeleton.gameObject.activeInHierarchy || skeleton.skeletonDataAsset == null) continue;
                skeleton.Initialize(true);
                string name = skeleton.AnimationName;
                var data = skeleton.skeletonDataAsset.GetSkeletonData(false);
                if (string.IsNullOrEmpty(name) || data.FindAnimation(name) == null)
                    name = data.FindAnimation("idle") != null ? "idle" : data.Animations.Count > 0 ? data.Animations.Items[0].Name : "";
                if (!string.IsNullOrEmpty(name)) skeleton.AnimationState.SetAnimation(0, name, true);
                skeleton.Update(time);
                skeleton.LateUpdate();
            }
            var systems = root.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                var ps = systems[i];
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.useAutoRandomSeed = false;
                ps.randomSeed = unchecked((uint)(settings.seed + i + 1));
            }
            if (settings.particles)
            {
                foreach (var ps in systems)
                {
                    bool child = false;
                    for (var parent = ps.transform.parent; parent != null && parent != root.transform.parent; parent = parent.parent)
                        if (parent.GetComponent<ParticleSystem>() != null) { child = true; break; }
                    if (!child) { ps.Simulate(Mathf.Clamp(settings.sampleTime, 0, 60), true, true, true); ps.Pause(true); }
                }
            }
            foreach (var tilemap in root.GetComponentsInChildren<Tilemap>(true))
            {
                float rate = tilemap.animationFrameRate;
                foreach (var cell in tilemap.cellBounds.allPositionsWithin)
                {
                    int count = tilemap.GetAnimationFrameCount(cell);
                    if (count > 1) tilemap.SetAnimationFrame(cell, Mathf.FloorToInt(time * rate) % count);
                }
                tilemap.animationFrameRate = 0;
            }
            if (root.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterials.Any(m => m != null && m.shader != null && m.shader.name.Contains("UvMove"))))
                Warnings.Add("含时间驱动 Shader；固定采样时间不控制 Shader 内置 _Time。");
        }

        internal void Apply(StageCaptureSettings settings)
        {
            HasBounds = false;
            var bounds = new Bounds();
            foreach (var renderer in renderers)
            {
                bool visible = rendererEnabled[renderer] && Allowed(renderer.transform, false) && (!(renderer is ParticleSystemRenderer) || settings.particles);
                renderer.enabled = visible;
                if (!visible || !Allowed(renderer.transform, true)) continue;
                Bounds item;
                var tilemap = renderer.GetComponent<Tilemap>();
                if (tilemap != null) { if (!tileBounds.TryGetValue(tilemap, out item)) continue; }
                else item = renderer.bounds;
                if (item.size.sqrMagnitude < 0.000001f) continue;
                if (!HasBounds) { bounds = item; HasBounds = true; } else bounds.Encapsulate(item);
            }
            ContentBounds = bounds;
            globalLight.intensity = settings.presentation ? Mathf.Max(0, settings.lightIntensity) : 1f;
        }

        internal void Fit(StageCaptureSettings settings, StageCaptureFrame frame)
        {
            if (!HasBounds) throw new InvalidOperationException("没有参与取景的可见地图内容，请检查节点显示/取景选项。");
            frame.center = ContentBounds.center;
            frame.halfHeight = Mathf.Max(0.05f, Mathf.Max(ContentBounds.extents.y, ContentBounds.extents.x / settings.Aspect) * (1 + 2 * settings.padding));
            frame.manual = false;
        }

        internal Texture2D Render(StageCaptureSettings settings, StageCaptureFrame frame, int width, int height)
        {
            if (width < 1 || height < 1 || width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize || (long)width * height > 33554432L)
                throw new InvalidOperationException("输出超过显卡纹理限制或 3200 万像素上限，请降低分辨率。");
            if (!frame.manual) Fit(settings, frame);
            var camera = preview.camera;
            float z = Mathf.Max(20, ContentBounds.extents.z + 20);
            camera.transform.SetPositionAndRotation(new Vector3(frame.center.x, frame.center.y, ContentBounds.center.z - z), Quaternion.identity);
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = z * 2 + 100;
            camera.orthographicSize = Mathf.Max(0.05f, frame.halfHeight);
            var color = ResolveBackground(settings);
            color.a = settings.transparent ? 0 : 1;
            if (settings.transparent) color = Color.clear;
            camera.backgroundColor = color;
            return RenderCamera(width, height);
        }

        private Color ResolveBackground(StageCaptureSettings settings)
        {
            Warnings.Remove(BackgroundWarning);
            BackgroundSource = settings.transparent ? "透明背景" : "手动背景";
            ResolvedBackground = settings.background;
            if (settings.transparent || settings.manualBackground) return ResolvedBackground;

            var land = renderers.OfType<SpriteRenderer>()
                .Where(r => r.name == "Land" && r.enabled && r.sprite != null && Allowed(r.transform, false))
                .OrderByDescending(r => r.bounds.size.x * r.bounds.size.y).FirstOrDefault();
            if (!backgroundSampled || sampledLand != land || !Mathf.Approximately(sampledLight, globalLight.intensity))
            {
                sampledLand = land;
                sampledLight = globalLight.intensity;
                backgroundSampled = true;
                sampledBackground = Color.clear;
                if (land != null) TrySampleLand(land, out sampledBackground);
            }
            if (sampledBackground.a > 0.99f)
            {
                // ReadPixels gives display-encoded sRGB; Camera background accepts display color and URP converts it when needed.
                ResolvedBackground = sampledBackground;
                BackgroundSource = lookup[land.transform].path;
            }
            else
            {
                BackgroundSource = "取色失败，使用备用颜色";
                Warnings.Add(BackgroundWarning);
            }
            return ResolvedBackground;
        }

        private bool TrySampleLand(SpriteRenderer land, out Color color)
        {
            color = Color.clear;
            var camera = preview.camera;
            Vector3 position = camera.transform.position;
            Quaternion rotation = camera.transform.rotation;
            float size = camera.orthographicSize, near = camera.nearClipPlane, far = camera.farClipPlane;
            Color background = camera.backgroundColor;
            var enabled = renderers.Select(r => r.enabled).ToArray();
            Texture2D sample = null;
            try
            {
                // Render the clone's actual material/tint rather than reading an imported texture or altering Read/Write settings.
                foreach (var renderer in renderers) renderer.enabled = renderer == land;
                Bounds bounds = land.bounds;
                float half = Mathf.Max(bounds.extents.x, bounds.extents.y);
                if (half < 0.0001f) return false;
                camera.transform.SetPositionAndRotation(bounds.center - Vector3.forward * (bounds.extents.z + 20), Quaternion.identity);
                camera.orthographicSize = half * 1.02f;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = bounds.size.z + 100;
                camera.backgroundColor = Color.clear;
                const int resolution = 128;
                sample = RenderCamera(resolution, resolution);
                var pixels = sample.GetPixels32();
                var counts = new Dictionary<int, int>();
                var sums = new Dictionary<int, Vector3>();
                int total = 0;
                // Inset from the sprite bounds to avoid antialiased/transparent borders; sample all four edges.
                for (int side = 0; side < 4; side++)
                for (int step = 0; step < 24; step++)
                {
                    float t = 0.08f + 0.84f * step / 23f;
                    float u = side < 2 ? (side == 0 ? 0.04f : 0.96f) : t;
                    float v = side >= 2 ? (side == 2 ? 0.04f : 0.96f) : t;
                    float x = Mathf.Lerp(bounds.min.x, bounds.max.x, u);
                    float y = Mathf.Lerp(bounds.min.y, bounds.max.y, v);
                    int px = Mathf.Clamp(Mathf.FloorToInt(((x - bounds.center.x) / (2 * camera.orthographicSize) + 0.5f) * resolution), 0, resolution - 1);
                    int py = Mathf.Clamp(Mathf.FloorToInt(((y - bounds.center.y) / (2 * camera.orthographicSize) + 0.5f) * resolution), 0, resolution - 1);
                    Color32 pixel = pixels[py * resolution + px];
                    if (pixel.a < 250) continue;
                    int key = (pixel.r >> 3) << 10 | (pixel.g >> 3) << 5 | (pixel.b >> 3);
                    if (!counts.ContainsKey(key)) { counts[key] = 0; sums[key] = Vector3.zero; }
                    counts[key]++;
                    sums[key] += new Vector3(pixel.r, pixel.g, pixel.b);
                    total++;
                }
                if (total < 48) return false;
                int dominant = counts.OrderByDescending(pair => pair.Value).First().Key;
                if (counts[dominant] < total * 0.7f) return false;
                Vector3 rgb = sums[dominant] / (counts[dominant] * 255f);
                color = new Color(rgb.x, rgb.y, rgb.z, 1);
                return true;
            }
            finally
            {
                if (sample != null) Object.DestroyImmediate(sample);
                for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = enabled[i];
                camera.transform.SetPositionAndRotation(position, rotation);
                camera.orthographicSize = size;
                camera.nearClipPlane = near;
                camera.farClipPlane = far;
                camera.backgroundColor = background;
            }
        }

        private Texture2D RenderCamera(int width, int height)
        {
            var camera = preview.camera;
            var previous = RenderTexture.active;
            var texture = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D image = null;
            RenderTexture previewTarget = null;
            bool begun = false;
            try
            {
                // Pair Begin/End to restore Unity's preview render context. Read our own RT before EndPreview's alpha processing.
                preview.BeginPreview(new Rect(0, 0, 32, 32), GUIStyle.none);
                begun = true;
                previewTarget = camera.targetTexture;
                camera.targetTexture = texture;
                camera.aspect = (float)width / height;
                preview.Render(true);
                RenderTexture.active = texture;
                image = new Texture2D(width, height, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave };
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);
                return image;
            }
            catch { if (image != null) Object.DestroyImmediate(image); throw; }
            finally
            {
                if (begun)
                {
                    camera.targetTexture = previewTarget;
                    preview.EndPreview();
                }
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(texture);
            }
        }

        internal static string Export(string assetPath, StageCaptureSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.outputFolder)) throw new InvalidOperationException("请选择输出目录。");
            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            string name = Path.GetFileNameWithoutExtension(assetPath) + "_" + settings.RatioKey + "_" + settings.outputWidth + "x" + settings.OutputHeight + ".png";
            string path = Path.Combine(Path.GetFullPath(settings.outputFolder), name);
            if (File.Exists(path) && !settings.overwrite) return "跳过：" + path;
            using (var session = new StageCaptureSession(assetPath, settings.Map(guid), settings))
            {
                Texture2D image = null;
                try
                {
                    image = session.Render(settings, settings.Map(guid).Frame(settings.RatioKey), settings.outputWidth, settings.OutputHeight);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temp = path + ".tmp";
                    try
                    {
                        File.WriteAllBytes(temp, image.EncodeToPNG());
                        if (File.Exists(path))
                        {
                            if (!settings.overwrite) return "跳过：" + path;
                            File.Replace(temp, path, null);
                        }
                        else File.Move(temp, path);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    string projectRoot = Path.GetFullPath(".") + Path.DirectorySeparatorChar;
                    if (path.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        string relative = path.Substring(projectRoot.Length).Replace('\\', '/');
                        if (relative.StartsWith("Assets/", StringComparison.Ordinal)) AssetDatabase.ImportAsset(relative);
                    }
                    return "完成：" + path + (session.Warnings.Count > 0 ? "\n提示：" + string.Join("；", session.Warnings.Distinct()) : "");
                }
                finally { if (image != null) Object.DestroyImmediate(image); }
            }
        }

        private static bool TryTileBounds(Tilemap map, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            // Use occupied tiles and sprite geometry, not stale cellBounds or padded renderer chunk bounds.
            foreach (var cell in map.cellBounds.allPositionsWithin)
            {
                if (!map.HasTile(cell)) continue;
                var sprite = map.GetSprite(cell);
                var local = sprite != null ? sprite.bounds : new Bounds(Vector3.zero, Vector3.one);
                var matrix = map.transform.localToWorldMatrix * Matrix4x4.Translate(map.CellToLocalInterpolated((Vector3)cell + map.tileAnchor)) * map.orientationMatrix * map.GetTransformMatrix(cell);
                for (int corner = 0; corner < 8; corner++)
                {
                    var point = matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                    if (!any) { bounds = new Bounds(point, Vector3.zero); any = true; } else bounds.Encapsulate(point);
                }
            }
            return any;
        }

        public void Dispose()
        {
            if (preview != null) { preview.Cleanup(); preview = null; }
            root = null;
        }
    }
}
