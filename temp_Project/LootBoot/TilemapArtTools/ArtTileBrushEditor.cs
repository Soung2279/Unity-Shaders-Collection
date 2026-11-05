using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace TilemapArtTools
{
    [CustomEditor(typeof(ArtTileBrush))]
    public class ArtTileBrushEditor : GridBrushEditor
    {
        private ArtTileBrush Brush => (ArtTileBrush)target;
        public override void OnPaintInspectorGUI() => DrawSettings(Brush);
        public override void OnInspectorGUI() => DrawSettings(Brush);
        public static void DrawSettings(ArtTileBrush brush)
        {
            if (brush is ArtRandomTileBrush random) { ArtIndependentBrushPanels.DrawRandom(random); return; }
            if (brush is ArtMaskTileBrush mask) { ArtIndependentBrushPanels.DrawMask(mask); return; }
            brush.Prepare();
            if (GUILayout.Button("地形注册（按 Palette 分类）")) ArtTerrainRegistryWindow.Open();
            var so = new SerializedObject(brush); so.Update();
            int mode=EditorGUILayout.Popup("绘制方式",brush.mode==ArtTileBrush.PaintMode.自动封边?1:0,new[]{"普通取样","自动封边"});
            if(mode!=(brush.mode==ArtTileBrush.PaintMode.自动封边?1:0)){Undo.RecordObject(brush,"切换封边绘制方式");brush.mode=mode==1?ArtTileBrush.PaintMode.自动封边:ArtTileBrush.PaintMode.普通;EditorUtility.SetDirty(brush);so.Update();}
            foreach (var name in new[] { "terrain", "borderMode", "footprint", "onlyEmpty" }) EditorGUILayout.PropertyField(so.FindProperty(name));
            so.ApplyModifiedProperties();
            EditorGUILayout.HelpBox("自动封边使用框选宽高填充地形。随机和蒙版已拆分为独立笔刷，请在 Tile Palette 的 Brush 下拉中切换。", MessageType.Info);
            if (brush.terrain && !string.IsNullOrEmpty(brush.terrain.limitations)) EditorGUILayout.HelpBox(brush.terrain.limitations, MessageType.Warning);
            if (!string.IsNullOrEmpty(brush.status)) EditorGUILayout.HelpBox(brush.status, MessageType.None);
            if (GUILayout.Button("修复当前选区封边（仅当前地形，可撤销）"))
            {
                var go = GridSelection.target; var map = go ? go.GetComponent<Tilemap>() : null;
                var bounds = GridSelection.position;
                if (GridSelection.active && brush.terrain && brush.ValidateTarget(map) && (long)bounds.size.x * bounds.size.y * bounds.size.z <= 262144)
                { Undo.RegisterCompleteObjectUndo(map, "修复选区封边"); var positions = new System.Collections.Generic.List<Vector3Int>(); foreach (var p in bounds.allPositionsWithin) positions.Add(p); int missing = brush.Repair(map, positions, false); brush.status = $"修复选区完成，缺少规则：{missing} 格。"; EditorUtility.SetDirty(map); }
                else brush.status = "请先在有效目标 Tilemap 上框选区域，并配置地形/蒙版。";
            }
        }
        // No base selection inspector: it can delete/transform cells without our mask filter.
        public override void OnSelectionInspectorGUI() => EditorGUILayout.HelpBox("此笔刷不支持直接改选区或移动。可取样重绘；需要原生选区编辑时切回 Default Brush（不受本工具蒙版保护）。", MessageType.Info);
        public override void OnSelectionSceneGUI(GridLayout grid, GameObject target) { }
        public override void FloodFillPreview(GridLayout grid, GameObject target, Vector3Int p) { ClearPreview(); }
        public override void PaintPreview(GridLayout grid, GameObject target, Vector3Int p) => Preview(target, Brush.PaintBounds(p));
        public override void BoxFillPreview(GridLayout grid, GameObject target, BoundsInt bounds) => Preview(target, bounds);
        private Tilemap previewMap;
        public override void ClearPreview()
        {
            if (previewMap) previewMap.ClearAllEditorPreviewTiles(); previewMap = null;
            base.ClearPreview();
        }
        private void Preview(GameObject target, BoundsInt bounds)
        {
            ClearPreview(); var map = target ? target.GetComponent<Tilemap>() : null;
            if (!Brush.ValidateTarget(map) || (long)bounds.size.x * bounds.size.y * bounds.size.z > 8192) return;
            previewMap = map;
            foreach (var p in bounds.allPositionsWithin)
            {
                if (!Brush.Allowed(map, p) || (Brush.onlyEmpty && map.HasTile(p))) continue;
                var tile = Brush.TileAt(p, p - bounds.min, out var matrix, out var color);
                if (!tile) continue;
                map.SetEditorPreviewTile(p, tile); map.SetEditorPreviewTransformMatrix(p, matrix); map.SetEditorPreviewColor(p, color);
            }
            if (Brush.mode == ArtTileBrush.PaintMode.自动封边 && Brush.terrain)
            {
                var affected = new System.Collections.Generic.HashSet<Vector3Int>();
                foreach (var p in bounds.allPositionsWithin) { affected.Add(p); foreach (var d in ArtTerrainProfile.Directions) affected.Add(p + d); }
                foreach (var p in affected)
                {
                    if (!Brush.Allowed(map, p) || !Brush.terrain.Contains(map.GetTile(p)) && !Brush.terrain.Contains(map.GetEditorPreviewTile(p))) continue;
                    UnityEngine.Tilemaps.TileBase GetPreviewTile(Vector3Int n) { var t=map.GetEditorPreviewTile(n); return t ? t : map.GetTile(n); }
                    var tile = Brush.terrain.ResolveAt(GetPreviewTile,p,Brush.borderMode,out _);
                    map.SetEditorPreviewTile(p, tile); map.SetEditorPreviewTransformMatrix(p, Matrix4x4.identity); map.SetEditorPreviewColor(p, Color.white);
                }
            }
        }
        public override void OnPaintSceneGUI(GridLayout grid, GameObject target, BoundsInt bounds, GridBrushBase.Tool tool, bool executing)
        {
            // Refresh every repaint, including when mask contents/settings change without mouse movement.
            if (Event.current.type == EventType.Repaint)
            {
                if (tool == GridBrushBase.Tool.Paint) Preview(target, Brush.PaintBounds(bounds.min));
                else if (tool == GridBrushBase.Tool.Box) Preview(target, bounds);
                else ClearPreview();
                var map = target ? target.GetComponent<Tilemap>() : null;
                if (!map || Brush.IsPalette(target)) return;
                var region = tool == GridBrushBase.Tool.Box ? bounds : Brush.PaintBounds(bounds.min);
                if ((long)region.size.x * region.size.y * region.size.z > 8192) return;
                bool valid = Brush.ValidateTarget(map);
                foreach (var p in region.allPositionsWithin)
                {
                    bool allowed = valid && Brush.Allowed(map, p);
                    var corners = new[] { map.CellToWorld(p), map.CellToWorld(p + Vector3Int.right), map.CellToWorld(p + Vector3Int.right + Vector3Int.up), map.CellToWorld(p + Vector3Int.up) };
                    Handles.DrawSolidRectangleWithOutline(corners, allowed ? new Color(0, 1, .2f, .04f) : new Color(1, 0, 0, .18f), allowed ? new Color(0, 1, .3f, .5f) : Color.red);
                }
            }
        }
    }

    public class ArtTileToolsWindow : EditorWindow
    {
        private ArtTileBrush brush;
        private Vector2 scroll;
        [MenuItem("Tools/Tilemap Art/美术瓦片工作台")]
        public static void Open() => GetWindow<ArtTileToolsWindow>("美术瓦片工作台");
        private void OnEnable() { Selection.selectionChanged += Repaint; brush = GridPaintingState.gridBrush as ArtTileBrush; }
        private void OnDisable() { Selection.selectionChanged -= Repaint; }
        private void OnGUI()
        {
            if (brush is ArtRandomTileBrush || brush is ArtMaskTileBrush) brush = null;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("美术瓦片工作台", EditorStyles.boldLabel);
            brush = (ArtTileBrush)EditorGUILayout.ObjectField("笔刷配置", brush, typeof(ArtTileBrush), false);
            if (!brush && GridPaintingState.gridBrush is ArtTileBrush active && !(active is ArtRandomTileBrush) && !(active is ArtMaskTileBrush)) brush = active;
            if (GUILayout.Button("创建独立笔刷配置"))
            {
                var path = EditorUtility.SaveFilePanelInProject("创建美术笔刷", "ArtTileBrush", "asset", "保存笔刷配置");
                if (!string.IsNullOrEmpty(path)) { brush = CreateInstance<ArtTileBrush>(); AssetDatabase.CreateAsset(brush, path); }
            }
            EditorGUILayout.HelpBox("在 Tile Palette 的 Brush 下拉中选择美术瓦片笔刷或已保存的笔刷配置。此窗口不替换 Unity Tile Palette。", MessageType.Info);
            if (brush)
            {
                if (GridPaintingState.gridBrush != brush) EditorGUILayout.HelpBox("当前 Palette 使用的不是此笔刷配置。请在 Brush 下拉选择对应资产。", MessageType.Warning);
                ArtTileBrushEditor.DrawSettings(brush);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
