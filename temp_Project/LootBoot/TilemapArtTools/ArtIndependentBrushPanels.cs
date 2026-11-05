using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace TilemapArtTools
{
    [CustomEditor(typeof(ArtRandomTileBrush))]
    public class ArtRandomTileBrushEditor : ArtTileBrushEditor { }
    [CustomEditor(typeof(ArtMaskTileBrush))]
    public class ArtMaskTileBrushEditor : ArtTileBrushEditor { }

    public static class ArtIndependentBrushPanels
    {
        public static void DrawRandom(ArtRandomTileBrush brush)
        {
            brush.Prepare();
            EditorGUILayout.LabelField("随机瓦片笔刷",EditorStyles.boldLabel);
            var so=new SerializedObject(brush);so.Update();
            foreach(var field in new[]{"candidates","density","seed","footprint","onlyEmpty"})EditorGUILayout.PropertyField(so.FindProperty(field),true);
            so.ApplyModifiedProperties();
            if(GUILayout.Button("从当前框选取样建立随机候选"))brush.CaptureCandidates();
            EditorGUILayout.HelpBox("在 Palette 框选后点击上方按钮收集候选；空格和重复项会忽略。随机笔刷不执行自动封边，也不使用蒙版。",MessageType.Info);
            if(!string.IsNullOrEmpty(brush.status))EditorGUILayout.HelpBox(brush.status,MessageType.None);
        }
        public static void DrawMask(ArtMaskTileBrush brush)
        {
            brush.Prepare();
            EditorGUILayout.LabelField("蒙版瓦片笔刷",EditorStyles.boldLabel);
            var so=new SerializedObject(brush);so.Update();EditorGUILayout.PropertyField(so.FindProperty("onlyEmpty"));so.ApplyModifiedProperties();
            var old=GUI.backgroundColor;GUI.backgroundColor=brush.maskEnabled?new Color(.45f,.85f,.5f):new Color(.65f,.65f,.65f);
            if(GUILayout.Button(brush.maskEnabled?"蒙版：已启用":"蒙版：已关闭")){brush.maskEnabled=!brush.maskEnabled;SceneView.RepaintAll();}
            GUI.backgroundColor=old;
            brush.maskSource=(Tilemap)EditorGUILayout.ObjectField("蒙版来源 A",brush.maskSource,typeof(Tilemap),true);
            brush.maskTarget=(Tilemap)EditorGUILayout.ObjectField("绘制目标 B",brush.maskTarget,typeof(Tilemap),true);
            EditorGUILayout.HelpBox("使用 Palette 框选的排列和尺寸绘制。启用后只允许在 A 实际有 Tile 的格子上修改 B，擦除同样受限。不执行随机或自动封边。A/B 与开关为会话配置，重载后需重新指定。",MessageType.Info);
            if(!string.IsNullOrEmpty(brush.status))EditorGUILayout.HelpBox(brush.status,MessageType.None);
        }
    }

    public abstract class ArtIndependentBrushWindow<T> : EditorWindow where T : ArtTileBrush
    {
        [SerializeField] private T brush;
        private Vector2 scroll;
        protected abstract string BrushTitle { get; }
        protected abstract void DrawBrush(T value);
        protected void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField(BrushTitle,EditorStyles.boldLabel);
            brush=(T)EditorGUILayout.ObjectField("独立笔刷配置",brush,typeof(T),false);
            if(!brush && GridPaintingState.gridBrush is T active)brush=active;
            if(GUILayout.Button("创建独立配置资产"))
            {
                var path=EditorUtility.SaveFilePanelInProject("保存"+BrushTitle,typeof(T).Name,"asset","此配置与其他笔刷独立");
                if(!string.IsNullOrEmpty(path)){brush=CreateInstance<T>();brush.Prepare();AssetDatabase.CreateAsset(brush,path);}
            }
            EditorGUILayout.HelpBox("请在 Tile Palette 的 Brush 下拉选择对应笔刷或配置。",MessageType.Info);
            if(brush)
            {
                if(GridPaintingState.gridBrush!=brush)EditorGUILayout.HelpBox("当前 Palette 使用的不是此笔刷配置。",MessageType.Warning);
                DrawBrush(brush);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
