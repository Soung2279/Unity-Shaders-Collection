using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace TilemapArtTools
{
    [CustomGridBrush(false, false, false, "美术瓦片笔刷 / Art Tile Brush")]
    public class ArtTileBrush : GridBrush
    {
        public enum PaintMode { 普通, 自动封边, 随机 }
        [Serializable] public class Candidate { public TileBase tile; [Min(0)] public float weight = 1; }
        public PaintMode mode;
        public ArtTerrainProfile terrain;
        public ArtTerrainProfile.BorderMode borderMode = ArtTerrainProfile.BorderMode.多块有序;
        public Candidate[] candidates = Array.Empty<Candidate>();
        [Range(0, 1)] public float density = 1;
        public int seed = 12345;
        public bool onlyEmpty;
        public Vector2Int footprint = Vector2Int.one;
        [NonSerialized] public bool maskEnabled;
        [NonSerialized] public Tilemap maskSource;
        [NonSerialized] public Tilemap maskTarget;
        [NonSerialized] public string status;
        [NonSerialized] public bool registrationChoicePending;
        public bool IsPalette(GameObject go)
        {
            if (go == null) return false;
            if (EditorUtility.IsPersistent(go) || !go.scene.IsValid()) return true;
            // Prefab Mode also uses a Preview Scene: do not mistake a level prefab for a Palette.
            var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(go);
            if (stage != null)
            {
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(stage.assetPath))
                    if (asset is GridPalette) return true;
                return false;
            }
            return UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(go.scene)
                || (go.transform.root.hideFlags & HideFlags.HideAndDontSave) != 0;
        }
        public virtual void Prepare() { if (mode == PaintMode.随机) mode = PaintMode.普通; maskEnabled = false; }
        public bool ValidateTarget(Tilemap map, bool erase = false)
        {
            Prepare();
            if (!map) { status = "未选择有效 Tilemap 绘制目标。"; return false; }
            if (IsPalette(map.gameObject)) { status = "不允许写入 Palette 或非 Prefab 编辑用的预览对象，请选择场景/关卡 Prefab 的 Tilemap。"; return false; }
            if (!erase && registrationChoicePending && mode == PaintMode.自动封边) { status = "取样匹配多个地形，请重新取样并选择对应配置后绘制。"; return false; }
            if (!erase && mode == PaintMode.自动封边 && terrain && !terrain.Center(borderMode)) { status = "当前地形尚未配置此封边模式的中心，请在注册窗口配置或切换模式。"; return false; }
            if (!maskEnabled) return true;
            if (!maskSource || !maskTarget) { status = "蒙版已开启但未配置 A/B 层，已阻止绘制。"; return false; }
            if (map != maskTarget) { status = "蒙版仅绑定指定 B 层，当前目标不是 B，已阻止绘制。"; return false; }
            if (maskSource == map || maskSource.layoutGrid != map.layoutGrid || !map.layoutGrid || map.layoutGrid.cellLayout != GridLayout.CellLayout.Rectangle || !MatrixEqual(maskSource.transform.localToWorldMatrix, map.transform.localToWorldMatrix) || maskSource.tileAnchor != map.tileAnchor)
            { status = "A/B 必须是同一 Grid 下对齐的矩形 Tilemap，且不能是同一层。"; return false; }
            return true;
        }
        private static bool MatrixEqual(Matrix4x4 a, Matrix4x4 b)
        { for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > .0001f) return false; return true; }
        public bool Allowed(Tilemap map, Vector3Int p) => !maskEnabled || (map == maskTarget && maskSource && maskSource.HasTile(p));
        private float RandomAt(Vector3Int p, uint salt)
        {
            unchecked { uint h = (uint)seed ^ salt; h = (h ^ (uint)p.x) * 16777619u; h = (h ^ (uint)p.y) * 16777619u; h = (h ^ (uint)p.z) * 16777619u; h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; return (h & 0xffffff) / 16777216f; }
        }
        public TileBase TileAt(Vector3Int p, Vector3Int local, out Matrix4x4 matrix, out Color color)
        {
            Prepare();
            matrix = Matrix4x4.identity; color = Color.white;
            if (mode == PaintMode.随机)
            {
                if (RandomAt(p, 17) >= density) return null;
                float total = 0; foreach (var c in candidates) if (c != null && c.tile && c.weight > 0) total += c.weight;
                float r = RandomAt(p, 971) * total;
                foreach (var c in candidates) if (c != null && c.tile && c.weight > 0) { r -= c.weight; if (r < 0) return c.tile; }
                return null;
            }
            if (mode == PaintMode.自动封边 && terrain) return terrain.Center(borderMode);
            if (cells.Length == 0) return null;
            var cell = cells[GetCellIndexWrapAround(local.x, local.y, local.z)];
            matrix = cell.matrix; color = cell.color; return cell.tile;
        }
        public BoundsInt PaintBounds(Vector3Int p)
        {
            Prepare();
            if (mode == PaintMode.普通) return new BoundsInt(p - pivot, size);
            var dimensions = new Vector3Int(Mathf.Max(1, footprint.x), Mathf.Max(1, footprint.y), 1);
            var anchor = mode == PaintMode.自动封边 ? new Vector3Int(Mathf.Clamp(pivot.x, 0, dimensions.x - 1), Mathf.Clamp(pivot.y, 0, dimensions.y - 1), 0) : Vector3Int.zero;
            return new BoundsInt(p - anchor, dimensions);
        }
        public override void Paint(GridLayout grid, GameObject target, Vector3Int p) => Apply(target, PaintBounds(p), false);
        public override void Erase(GridLayout grid, GameObject target, Vector3Int p) => Apply(target, PaintBounds(p), true);
        public override void BoxFill(GridLayout grid, GameObject target, BoundsInt bounds) => Apply(target, bounds, false);
        public override void BoxErase(GridLayout grid, GameObject target, BoundsInt bounds) => Apply(target, bounds, true);
        private void Apply(GameObject target, BoundsInt bounds, bool erase)
        {
            var map = target ? target.GetComponent<Tilemap>() : null;
            if (!ValidateTarget(map, erase)) return;
            if ((long)bounds.size.x * bounds.size.y * bounds.size.z > 262144) { status = "单次区域过大，请分块绘制。"; return; }
            var repairTerrain = terrain;
            // If the selection was cleared, erasing can still identify the registered
            // terrain from the actual removed tiles. Never infer an ambiguous profile.
            if (erase && mode == PaintMode.自动封边 && !repairTerrain)
            {
                var removed = new HashSet<TileBase>();
                foreach (var p in bounds.allPositionsWithin) if (Allowed(map,p) && map.GetTile(p)) removed.Add(map.GetTile(p));
                var matches = new List<ArtTerrainProfile>();
                foreach(var guid in AssetDatabase.FindAssets("t:ArtTerrainProfile"))
                {
                    var candidate=AssetDatabase.LoadAssetAtPath<ArtTerrainProfile>(AssetDatabase.GUIDToAssetPath(guid));
                    if(candidate && System.Linq.Enumerable.Any(removed, candidate.Contains)) matches.Add(candidate);
                }
                if(matches.Count==1) terrain=repairTerrain=matches[0];
                else if(matches.Count>1) { status="擦除区域匹配多个地形，请先指定 Terrain 配置后重试。"; return; }
                if(terrain) UnityEditor.EditorUtility.SetDirty(this);
            }
            if (erase && mode == PaintMode.自动封边 && terrain && !terrain.Center(borderMode))
            { status="当前地形缺少此模式中心，无法安全更新擦除后的边框，请切换封边模式或完成注册。"; return; }
            Undo.RegisterCompleteObjectUndo(map, erase ? "美术瓦片擦除及封边" : "美术瓦片绘制");
            var affected = new HashSet<Vector3Int>();
            foreach (var p in bounds.allPositionsWithin)
            {
                if (!Allowed(map, p) || (!erase && onlyEmpty && map.HasTile(p))) continue;
                var tile = erase ? null : TileAt(p, p - bounds.min, out _, out _);
                if (!erase && !tile) continue;
                bool relevant = terrain && (terrain.Contains(map.GetTile(p)) || terrain.Contains(tile));
                Matrix4x4 matrix = Matrix4x4.identity; Color color = Color.white;
                if (!erase) TileAt(p, p - bounds.min, out matrix, out color);
                map.SetTiles(new[] { new TileChangeData(p, tile, color, matrix) }, false);
                if (relevant) { affected.Add(p); foreach (var d in ArtTerrainProfile.Directions) affected.Add(p + d); }
            }
            int missing = 0;
            if (mode == PaintMode.自动封边 && terrain) missing = Repair(map, affected);
            status = missing > 0 ? $"{missing} 格缺少对应边角规则，暂用中心瓦片；该素材不支持所有窄通道/孤岛组合。" : "完成（可撤销）。";
            EditorUtility.SetDirty(map);
        }
        public int Repair(Tilemap map, IEnumerable<Vector3Int> positions, bool expandOrderedRuns = true)
        {
            int missing = 0;
            var work = new HashSet<Vector3Int>(positions);
            if (expandOrderedRuns && borderMode == ArtTerrainProfile.BorderMode.多块有序)
            {
                // Changes at a run's start shift every following segment, not just immediate neighbours.
                var seeds = new List<Vector3Int>(work);
                foreach(var origin in seeds) foreach(var direction in new[]{Vector3Int.up,Vector3Int.down,Vector3Int.left,Vector3Int.right})
                {
                    var q=origin+direction;
                    while(work.Count<262144 && terrain.Contains(map.GetTile(q))) { work.Add(q); q+=direction; }
                }
            }
            foreach (var p in work)
            {
                if (!Allowed(map, p) || !terrain.Contains(map.GetTile(p))) continue;
                var tile = terrain.ResolveAt(map.GetTile, p, borderMode, out bool supported);
                if (!supported) missing++;
                map.SetTiles(new[] { new TileChangeData(p, tile, Color.white, Matrix4x4.identity) }, false);
            }
            return missing;
        }
        public void CaptureCandidates()
        {
            var list = new List<Candidate>(); var used = new HashSet<TileBase>();
            foreach (var c in cells) if (c.tile && used.Add(c.tile)) list.Add(new Candidate { tile = c.tile });
            Undo.RecordObject(this, "取样随机候选"); candidates = list.ToArray(); EditorUtility.SetDirty(this);
        }
        public override void FloodFill(GridLayout grid, GameObject target, Vector3Int p) { status = "此笔刷不支持洪水填充，请使用矩形绘制。"; Debug.LogWarning(status); }
        public override void MoveStart(GridLayout grid, GameObject target, BoundsInt bounds) { status = "此笔刷禁用移动选区，请用取样后重绘，避免绕过蒙版。"; }
        public override void MoveEnd(GridLayout grid, GameObject target, BoundsInt bounds) { }
        public override void Pick(GridLayout grid, GameObject target, BoundsInt bounds, Vector3Int start)
        {
            Prepare();
            base.Pick(grid, target, bounds, start);
            // Only Palette picking resolves registrations; scene eyedropping retains manual configuration.
            // Empty picks must not reset the eraser footprint or the active terrain.
            bool nonEmpty = Array.Exists(cells, cell => cell.tile != null);
            if (!(this is ArtRandomTileBrush) && !(this is ArtMaskTileBrush) && GridPaintingState.palette != null && target != GridPaintingState.scenePaintTarget)
            {
                ArtTerrainPicker.Resolve(this, GridPaintingState.palette);
                if (nonEmpty && mode == PaintMode.自动封边)
                {
                    footprint = new Vector2Int(Mathf.Max(1, bounds.size.x), Mathf.Max(1, bounds.size.y));
                    EditorUtility.SetDirty(this);
                }
            }
            // Picking never alters Palette assets; it only populates the brush's cells.
        }
    }
}
