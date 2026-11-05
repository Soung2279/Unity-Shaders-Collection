using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Game.Editor.StageTools
{
    public sealed class StageCaptureWindow : EditorWindow
    {
        private StageCaptureSettings settings;
        private string[] paths = Array.Empty<string>();
        private readonly HashSet<string> selected = new HashSet<string>();
        private readonly Dictionary<string, string> results = new Dictionary<string, string>();
        private readonly List<string> report = new List<string>();
        private string currentPath;
        private string search = "";
        private string nodeSearch = "";
        private string message = "选择地图后刷新预览；拖动平移，滚轮缩放。";
        private Vector2 listScroll, settingsScroll, nodeScroll;
        private StageCaptureSession session;
        private Texture2D image;
        private bool renderPending;
        private bool rebuildPending;
        private bool settingsDirty;
        private double saveAt;
        private Queue<string> queue;
        private int batchTotal;
        private int completed;
        private int failed;
        private int skipped;
        private StageCaptureSettings batchSettings;
        private Rect imageRect;
        private bool dragging;
        private bool showReport;
        private MessageType messageType = MessageType.Info;
        private bool Busy => queue != null;
        private StageCaptureMap Map => string.IsNullOrEmpty(currentPath) ? null : settings.Map(AssetDatabase.AssetPathToGUID(currentPath));
        private StageCaptureFrame Frame => Map?.Frame(settings.RatioKey);
        private static readonly Color Green = new Color(0.35f, 0.8f, 0.48f);
        private static readonly Color Blue = new Color(0.4f, 0.68f, 1f);
        private static readonly Color Red = new Color(1f, 0.4f, 0.36f);
        private static readonly Color Amber = new Color(1f, 0.75f, 0.3f);

        [MenuItem("Tools/StageTools/地图截图")]
        [MenuItem("TATools/关卡工具/地图截图", false, 20)]
        public static void OpenWindow()
        {
            var window = GetWindow<StageCaptureWindow>();
            window.titleContent = new GUIContent("地图截图");
            window.minSize = new Vector2(1050, 650);
            window.Show();
        }

        private static bool IsPrefabPath(string path)
        {
            return !string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)
                && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        }

        [MenuItem("Assets/地图截图/添加到截图列表", false, 2000)]
        private static void AddSelectionToCaptureList()
        {
            OpenWindow();
            GetWindow<StageCaptureWindow>().AddPrefabs(Selection.objects.Select(AssetDatabase.GetAssetPath));
        }

        [MenuItem("Assets/地图截图/添加到截图列表", true)]
        private static bool ValidateAddSelection()
        {
            return !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling
                && Selection.objects.Any(o => IsPrefabPath(AssetDatabase.GetAssetPath(o)));
        }

        internal void AddPrefabs(IEnumerable<string> assetPaths)
        {
            if (Busy)
            {
                SetMessage("请等待导出完成或取消后，再添加地图。", MessageType.Warning);
                return;
            }
            var additions = assetPaths.Where(IsPrefabPath).Distinct().ToArray();
            if (additions.Length == 0) return;
            if (settings.additionalPrefabGuids == null) settings.additionalPrefabGuids = new List<string>();
            foreach (string path in additions)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!settings.additionalPrefabGuids.Contains(guid)) settings.additionalPrefabGuids.Add(guid);
            }
            Scan();
            foreach (string path in additions) selected.Add(path);
            search = "";
            currentPath = additions[0];
            ReleasePreview();
            Changed(true);
            SaveSettings();
            SetMessage("已加入并勾选 " + additions.Length + " 个预制体（重复项自动合并）。", MessageType.Info);
        }

        private void OnEnable()
        {
            settings = StageCaptureSettings.Load();
            if (string.IsNullOrEmpty(settings.outputFolder))
                settings.outputFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../StageCaptures"));
            Scan();
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += ModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
        }

        private void OnDisable()
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= ModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= BeforeReload;
            BeforeReload();
        }

        private void BeforeReload()
        {
            if (Busy) FinishBatch(true);
            ReleasePreview();
            SaveSettings();
        }

        private void ModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) BeforeReload();
        }

        private void SaveSettings()
        {
            if (settings == null || !settingsDirty) return;
            try { settings.Save(); settingsDirty = false; }
            catch (Exception e) { SetMessage("配置保存失败：" + e.Message, MessageType.Error); }
        }

        private void Changed(bool rebuild = false)
        {
            settingsDirty = true;
            saveAt = EditorApplication.timeSinceStartup + 0.4;
            renderPending = true;
            rebuildPending |= rebuild;
            Repaint();
        }

        private void Scan()
        {
            bool validFolder = AssetDatabase.IsValidFolder(settings.scanFolder);
            var scanned = validFolder
                ? AssetDatabase.FindAssets("t:Prefab", new[] { settings.scanFolder })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(p => Path.GetFileNameWithoutExtension(p).StartsWith("Stage_", StringComparison.OrdinalIgnoreCase))
                : Enumerable.Empty<string>();
            var additional = (settings.additionalPrefabGuids ?? new List<string>())
                .Select(AssetDatabase.GUIDToAssetPath).Where(IsPrefabPath);
            paths = scanned.Concat(additional).Distinct()
                .OrderBy(p => Path.GetFileNameWithoutExtension(p), Comparer<string>.Create(EditorUtility.NaturalCompare))
                .ThenBy(p => p, StringComparer.Ordinal).ToArray();
            selected.RemoveWhere(p => !paths.Contains(p));
            if (!string.IsNullOrEmpty(currentPath) && !paths.Contains(currentPath)) { currentPath = null; ReleasePreview(); }
            SetMessage("截图列表共 " + paths.Length + " 个预制体（含手动添加）。" + (validFolder ? "" : "扫描目录无效，仍保留手动列表。"), validFolder ? MessageType.Info : MessageType.Warning);
        }

        private void SetMessage(string text, MessageType type)
        {
            message = text;
            messageType = type;
            Repaint();
        }

        private void ReleasePreview()
        {
            session?.Dispose();
            session = null;
            if (image != null) DestroyImmediate(image);
            image = null;
        }

        private void Tick()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (Busy) { BatchStep(); return; }
            if (settingsDirty && EditorApplication.timeSinceStartup >= saveAt) SaveSettings();
            if (!renderPending || string.IsNullOrEmpty(currentPath)) return;
            renderPending = false;
            try
            {
                if (session == null || rebuildPending)
                {
                    ReleasePreview();
                    session = new StageCaptureSession(currentPath, Map, settings);
                }
                rebuildPending = false;
                session.Apply(settings);
                int w = settings.Aspect >= 1 ? 1000 : Mathf.Max(1, Mathf.RoundToInt(1000 * settings.Aspect));
                int h = Mathf.Max(1, Mathf.RoundToInt(w / settings.Aspect));
                var next = session.Render(settings, Frame, w, h);
                if (image != null) DestroyImmediate(image);
                image = next;
                SetMessage("预览就绪：" + Path.GetFileNameWithoutExtension(currentPath) + (session.Warnings.Count > 0 ? "\n" + string.Join("\n", session.Warnings.Distinct()) : ""), session.Warnings.Count > 0 ? MessageType.Warning : MessageType.Info);
            }
            catch (Exception e)
            {
                ReleasePreview();
                rebuildPending = false;
                SetMessage("预览失败：" + e.Message, MessageType.Error);
                Debug.LogException(e);
            }
            Repaint();
        }

        private void OnGUI()
        {
            if (settings == null) return;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("地图截图", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label(Busy ? $"导出中 {completed}/{batchTotal}" : "编辑模式 · 原预制体不修改", EditorStyles.miniLabel);
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("请退出 Play Mode 后使用地图截图。", MessageType.Info);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(Busy)) DrawList();
                DrawPreview();
                using (new EditorGUI.DisabledScope(Busy)) DrawSettings();
            }
            EditorGUILayout.HelpBox(message, messageType);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(Busy || string.IsNullOrEmpty(currentPath)))
                {
                    if (Button("刷新预览", Green)) { rebuildPending = true; renderPending = true; }
                    if (Button("适配整图", Blue)) { Frame.manual = false; Changed(); }
                    if (Button("导出当前", Blue)) StartBatch(new[] { currentPath });
                }
                using (new EditorGUI.DisabledScope(Busy || selected.Count == 0))
                    if (Button("批量导出 (" + selected.Count + ")", Green)) StartBatch(paths.Where(selected.Contains));
                using (new EditorGUI.DisabledScope(!Busy))
                    if (Button("取消", Red)) FinishBatch(true);
                if (GUILayout.Button("打开输出目录") && Directory.Exists(settings.outputFolder)) EditorUtility.RevealInFinder(settings.outputFolder);
            }
            showReport = EditorGUILayout.Foldout(showReport, "导出记录（最近一次，可复制）");
            if (showReport) EditorGUILayout.TextArea(string.Join("\n", report), GUILayout.Height(90));
        }

        private static bool Button(string label, Color color)
        {
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = color;
            bool clicked = GUILayout.Button(label, GUILayout.Height(26));
            GUI.backgroundColor = old;
            return clicked;
        }

        private void DrawList()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(220)))
            {
                EditorGUILayout.LabelField("地图列表", EditorStyles.boldLabel);
                search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("全选筛选结果")) foreach (var p in VisiblePaths()) selected.Add(p);
                    if (GUILayout.Button("清空")) selected.Clear();
                }
                listScroll = EditorGUILayout.BeginScrollView(listScroll);
                foreach (var path in VisiblePaths())
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool value = EditorGUILayout.Toggle(selected.Contains(path), GUILayout.Width(18));
                        if (value) selected.Add(path); else selected.Remove(path);
                        Color old = GUI.backgroundColor;
                        if (currentPath == path) GUI.backgroundColor = Blue;
                        else if (results.TryGetValue(path, out var status)) GUI.backgroundColor = status == "失败" ? Red : status == "跳过" ? Amber : Green;
                        string suffix = results.TryGetValue(path, out var result) ? " · " + result : "";
                        if (GUILayout.Button(new GUIContent(Path.GetFileNameWithoutExtension(path) + suffix, path), EditorStyles.miniButton))
                        {
                            currentPath = path;
                            ReleasePreview();
                            Changed(true);
                        }
                        GUI.backgroundColor = old;
                    }
                }
                EditorGUILayout.EndScrollView();
                GUILayout.Label("地图 " + paths.Length + " / 勾选 " + selected.Count);
            }
        }

        private IEnumerable<string> VisiblePaths() => paths.Where(p => string.IsNullOrEmpty(search) || Path.GetFileNameWithoutExtension(p).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

        private void DrawPreview()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
            {
                GUILayout.Label(string.IsNullOrEmpty(currentPath) ? "选择左侧地图" : Path.GetFileNameWithoutExtension(currentPath), EditorStyles.boldLabel);
                Rect area = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                GUI.Box(area, GUIContent.none);
                float w = Mathf.Min(area.width - 16, (area.height - 16) * settings.Aspect);
                float h = w / settings.Aspect;
                imageRect = new Rect(area.center.x - w / 2, area.center.y - h / 2, w, h);
                if (image != null)
                {
                    EditorGUI.DrawTextureTransparent(imageRect, image, ScaleMode.StretchToFill);
                    GUI.Box(imageRect, GUIContent.none);
                    HandlePreviewInput();
                }
                else GUI.Label(area, Busy ? "正在逐图导出…" : "选择地图后生成预览", EditorStyles.centeredGreyMiniLabel);
                GUILayout.Label("锁定 " + settings.ratioWidth + ":" + settings.ratioHeight + " · 拖动平移 / 滚轮缩放 · 白框内为最终画面", EditorStyles.miniLabel);
                if (Frame != null && !Busy)
                {
                    EditorGUI.BeginChangeCheck();
                    Vector2 center = EditorGUILayout.Vector2Field("取景中心", Frame.center);
                    float height = EditorGUILayout.FloatField("取景高度（世界单位）", Frame.halfHeight * 2);
                    if (EditorGUI.EndChangeCheck()) { Frame.center = center; Frame.halfHeight = Mathf.Max(0.05f, height * 0.5f); Frame.manual = true; Changed(); }
                    GUILayout.Label(Frame.manual ? "当前：手动构图（本地图 / 本比例独立保存）" : "当前：自动整图", EditorStyles.miniLabel);
                }
            }
        }

        private void HandlePreviewInput()
        {
            if (Busy || Frame == null) return;
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && imageRect.Contains(e.mousePosition)) { dragging = true; e.Use(); }
            if (e.type == EventType.MouseUp && dragging) { dragging = false; e.Use(); }
            if (e.type == EventType.MouseDrag && dragging)
            {
                float units = Frame.halfHeight * 2 / imageRect.height;
                Frame.center += new Vector2(-e.delta.x, e.delta.y) * units;
                Frame.manual = true;
                Changed();
                e.Use();
            }
            if (e.type == EventType.ScrollWheel && imageRect.Contains(e.mousePosition))
            {
                Frame.halfHeight = Mathf.Clamp(Frame.halfHeight * Mathf.Exp(e.delta.y * 0.05f), 0.05f, 100000);
                Frame.manual = true;
                Changed();
                e.Use();
            }
        }

        private void DrawSettings()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(300)))
            {
                settingsScroll = EditorGUILayout.BeginScrollView(settingsScroll);
                float oldWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 125;
                EditorGUILayout.LabelField("截图设置", EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                int preset = settings.ratioWidth == 16 && settings.ratioHeight == 9 ? 0 : settings.ratioWidth == 9 && settings.ratioHeight == 16 ? 1 : settings.ratioWidth == 1 && settings.ratioHeight == 1 ? 2 : 3;
                int next = EditorGUILayout.Popup("宽高比", preset, new[] { "16:9 横版", "9:16 竖版", "1:1 方形", "自定义" });
                if (next != preset)
                {
                    settings.ratioWidth = next == 0 ? 16 : next == 1 ? 9 : next == 2 ? 1 : 4;
                    settings.ratioHeight = next == 0 ? 9 : next == 1 ? 16 : next == 2 ? 1 : 3;
                }
                if (next == 3)
                {
                    settings.ratioWidth = Mathf.Clamp(EditorGUILayout.IntField("比例宽", settings.ratioWidth), 1, 100);
                    settings.ratioHeight = Mathf.Clamp(EditorGUILayout.IntField("比例高", settings.ratioHeight), 1, 100);
                }
                settings.outputWidth = Mathf.Clamp(EditorGUILayout.IntField("输出宽度（像素）", settings.outputWidth), 64, 16384);
                EditorGUILayout.LabelField("输出尺寸", settings.outputWidth + " × " + settings.OutputHeight);
                settings.padding = EditorGUILayout.Slider("整图每侧留边", settings.padding, 0, 0.5f);
                settings.transparent = EditorGUILayout.Toggle("透明背景", settings.transparent);
                using (new EditorGUI.DisabledScope(settings.transparent))
                {
                    settings.manualBackground = !EditorGUILayout.Toggle("自动延伸地图底色", !settings.manualBackground);
                    settings.background = EditorGUILayout.ColorField(settings.manualBackground ? "背景颜色" : "取色失败备用颜色", settings.background);
                }
                if (EditorGUI.EndChangeCheck()) Changed();
                if (!settings.transparent && !settings.manualBackground && session != null)
                {
                    using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ColorField("当前地图底色", session.ResolvedBackground);
                    EditorGUILayout.LabelField(new GUIContent("来源：" + session.BackgroundSource, session.BackgroundSource), EditorStyles.wordWrappedMiniLabel);
                }
                EditorGUILayout.Space();
                EditorGUI.BeginChangeCheck();
                settings.presentation = EditorGUILayout.Toggle("展示灯光", settings.presentation);
                if (settings.presentation) settings.lightIntensity = EditorGUILayout.Slider("2D 灯光强度", settings.lightIntensity, 0, 3);
                settings.sampleAnimations = EditorGUILayout.Toggle("采样装饰动画", settings.sampleAnimations);
                settings.particles = EditorGUILayout.Toggle("包含粒子", settings.particles);
                if (settings.sampleAnimations || settings.particles)
                {
                    settings.sampleTime = EditorGUILayout.Slider("采样时间（秒）", settings.sampleTime, 0, 60);
                    settings.seed = EditorGUILayout.IntField("粒子随机种子", settings.seed);
                }
                if (EditorGUI.EndChangeCheck()) Changed(true);
                EditorGUILayout.HelpBox("使用项目 URP 2D Renderer；保留材质与 Y 排序，不执行战斗脚本。首版不叠加后处理。Shader 的 _Time 动画不保证固定。", MessageType.None);
                if (settings.transparent) EditorGUILayout.HelpBox("透明背景不会移除地图自身 Land 底图；需要时请在节点列表关闭。加法特效的透明合成需另行检查。", MessageType.Info);
                EditorGUILayout.Space();
                EditorGUI.BeginChangeCheck();
                settings.outputFolder = EditorGUILayout.TextField("输出目录", settings.outputFolder);
                settings.overwrite = EditorGUILayout.Toggle("覆盖同名 PNG", settings.overwrite);
                if (EditorGUI.EndChangeCheck()) Changed();
                if (GUILayout.Button("选择输出文件夹"))
                {
                    string folder = EditorUtility.OpenFolderPanel("截图输出目录", settings.outputFolder, "");
                    if (!string.IsNullOrEmpty(folder)) { settings.outputFolder = folder; Changed(); }
                }
                EditorGUI.BeginChangeCheck();
                settings.scanFolder = EditorGUILayout.TextField("扫描目录", settings.scanFolder);
                if (EditorGUI.EndChangeCheck()) { settingsDirty = true; saveAt = EditorApplication.timeSinceStartup + 0.4; }
                if (GUILayout.Button("重新扫描 Stage_ 预制体")) { Scan(); Changed(); }
                EditorGUILayout.LabelField("配置保存", StageCaptureSettings.SettingsPath, EditorStyles.miniLabel);
                EditorGUILayout.HelpBox("默认隐藏点位；Land 底图保留显示但不参与自动取景。勾选其‘取景’可将底图边缘也纳入。", MessageType.None);
                EditorGUILayout.Space();
                DrawNodes();
                EditorGUIUtility.labelWidth = oldWidth;
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawNodes()
        {
            EditorGUILayout.LabelField("节点过滤（父节点控制整个子树）", EditorStyles.boldLabel);
            if (session == null) { EditorGUILayout.LabelField("请先选择地图。", EditorStyles.miniLabel); return; }
            nodeSearch = EditorGUILayout.TextField(nodeSearch, EditorStyles.toolbarSearchField);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("显示", GUILayout.Width(32));
                GUILayout.Label("取景", GUILayout.Width(32));
                GUILayout.Label("节点名称（悬停显示路径）");
            }
            nodeScroll = EditorGUILayout.BeginScrollView(nodeScroll, GUILayout.Height(240));
            foreach (var node in session.Nodes)
            {
                if (!string.IsNullOrEmpty(nodeSearch) && node.path.IndexOf(nodeSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;
                // Show structural roots and renderable nodes; skip point-only leaves to keep large maps manageable.
                if (node.transform.childCount == 0 && node.transform.GetComponent<Renderer>() == null) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    bool visible = EditorGUILayout.Toggle(node.Visible, GUILayout.Width(32));
                    bool bounds = EditorGUILayout.Toggle(node.IncludeBounds, GUILayout.Width(32));
                    if (EditorGUI.EndChangeCheck()) { session.SetRule(node, Map, visible, bounds); Changed(); }
                    GUILayout.Label(new GUIContent(node.transform.name + (node.active ? "" : "（原本禁用）"), node.path), EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndScrollView();
            if (GUILayout.Button("恢复本地图节点默认值")) { Map.nodes.Clear(); Changed(true); }
        }

        private void StartBatch(IEnumerable<string> targets)
        {
            var array = targets.Where(p => !string.IsNullOrEmpty(p)).ToArray();
            if (array.Length == 0) return;
            if (string.IsNullOrWhiteSpace(settings.outputFolder)) { SetMessage("请选择输出目录。", MessageType.Error); return; }
            if (settings.outputWidth > SystemInfo.maxTextureSize || settings.OutputHeight > SystemInfo.maxTextureSize || (long)settings.outputWidth * settings.OutputHeight > 33554432L)
            { SetMessage("输出超过纹理限制或 3200 万像素上限。", MessageType.Error); return; }
            if (settings.overwrite && !EditorUtility.DisplayDialog("覆盖同名截图", "本次导出将替换输出目录中的同名 PNG，是否继续？", "继续", "取消")) return;
            SaveSettings();
            batchSettings = JsonUtility.FromJson<StageCaptureSettings>(JsonUtility.ToJson(settings));
            queue = new Queue<string>(array);
            batchTotal = array.Length;
            completed = failed = skipped = 0;
            report.Clear();
            report.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 开始导出 " + batchTotal + " 张");
            ReleasePreview();
            renderPending = false;
            SetMessage("开始批量导出；可在两张地图之间取消。", MessageType.Info);
        }

        private void BatchStep()
        {
            if (queue.Count == 0) { FinishBatch(false); return; }
            string path = queue.Dequeue();
            if (EditorUtility.DisplayCancelableProgressBar("地图截图", Path.GetFileNameWithoutExtension(path), (float)completed / batchTotal))
            { FinishBatch(true); return; }
            try
            {
                string result = StageCaptureSession.Export(path, batchSettings);
                bool skip = result.StartsWith("跳过", StringComparison.Ordinal);
                if (skip) skipped++;
                results[path] = skip ? "跳过" : "完成";
                report.Add(result);
            }
            catch (Exception e)
            {
                failed++;
                results[path] = "失败";
                report.Add("失败：" + path + "\n" + e.Message);
                Debug.LogError("[地图截图] " + path + "\n" + e);
            }
            completed++;
            Repaint();
        }

        private void FinishBatch(bool cancelled)
        {
            if (!Busy) return;
            queue = null;
            batchSettings = null;
            EditorUtility.ClearProgressBar();
            string summary = (cancelled ? "已取消" : "导出结束") + $"：成功 {completed - failed - skipped}，跳过 {skipped}，失败 {failed}，未处理 {batchTotal - completed}。";
            report.Add(summary);
            try
            {
                Directory.CreateDirectory("Library/StageCapture");
                File.WriteAllLines("Library/StageCapture/LastExport.log", report);
            }
            catch (Exception e) { Debug.LogWarning("[地图截图] 导出记录保存失败：" + e.Message); }
            SetMessage(summary, failed > 0 ? MessageType.Warning : MessageType.Info);
            showReport = true;
            rebuildPending = true;
        }
    }
}
