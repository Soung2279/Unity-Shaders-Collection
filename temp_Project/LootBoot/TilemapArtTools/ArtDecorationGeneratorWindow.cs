using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
namespace TilemapArtTools
{
    public class ArtDecorationGeneratorWindow : EditorWindow
    {
        [SerializeField] private ArtDecorationProfile profile;
        [SerializeField] private Tilemap land,water,way,mountain,output;
        [SerializeField] private SpriteRenderer landSprite;
        [SerializeField] private bool spriteBase=true;
        [SerializeField] private bool heatmap=true;
        private ArtDecorationGenerator.Result preview;
        private Tilemap previewTarget;
        private Vector2 scroll;
        private string message;
        private bool rebuilding;
        [MenuItem("Tools/Tilemap Art/装饰物程序化生成")]
        public static void Open()=>GetWindow<ArtDecorationGeneratorWindow>("装饰物生成");
        private void OnEnable()
        {
            minSize=new Vector2(430,600);SceneView.duringSceneGui+=DrawScene;Undo.undoRedoPerformed+=Invalidate;
            UnityEditor.SceneManagement.PrefabStage.prefabStageOpened+=OnPrefabOpened;
            UnityEditor.SceneManagement.PrefabStage.prefabStageClosing+=OnPrefabClosing;
            EditorApplication.delayCall+=BindCurrentPrefab;
        }
        private void OnDisable()
        {
            SceneView.duringSceneGui-=DrawScene;Undo.undoRedoPerformed-=Invalidate;
            UnityEditor.SceneManagement.PrefabStage.prefabStageOpened-=OnPrefabOpened;
            UnityEditor.SceneManagement.PrefabStage.prefabStageClosing-=OnPrefabClosing;
            EditorApplication.delayCall-=BindCurrentPrefab;
            Clear();
        }
        private void BindCurrentPrefab()
        {
            if(!this)return;
            var stage=UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
            if(stage!=null && stage.prefabContentsRoot)Bind(stage.prefabContentsRoot.transform);
        }
        private void OnPrefabOpened(UnityEditor.SceneManagement.PrefabStage stage)
        {
            if(stage.prefabContentsRoot)Bind(stage.prefabContentsRoot.transform);
        }
        private void OnPrefabClosing(UnityEditor.SceneManagement.PrefabStage stage)
        {
            Clear();land=water=way=mountain=output=null;landSprite=null;
            message="已关闭地图 Prefab；打开下一张地图时将自动识别图层。";Repaint();
        }
        private void Invalidate(){Clear();message="预览已清除，请重新生成。";Repaint();}
        private void Clear()
        {
            if(previewTarget)previewTarget.ClearAllEditorPreviewTiles();previewTarget=null;preview=null;SceneView.RepaintAll();
        }
        private void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("地图装饰物生成",EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            profile=(ArtDecorationProfile)EditorGUILayout.ObjectField("装饰配置",profile,typeof(ArtDecorationProfile),false);
            if(EditorGUI.EndChangeCheck())Clear();
            if(GUILayout.Button("打开装饰物注册"))ArtDecorationRegistryWindow.Open();
            if(profile)EditorGUILayout.ObjectField("画风 Palette",profile.palette,typeof(GameObject),false);
            if(GUILayout.Button("从当前选择 / Prefab 自动绑定图层"))Bind();
            EditorGUI.BeginChangeCheck();
            spriteBase=EditorGUILayout.Popup("基础区域类型",spriteBase?1:0,new[]{"Tilemap 占用区域","SpriteRenderer 矩形"})==1;
            if(spriteBase)landSprite=(SpriteRenderer)EditorGUILayout.ObjectField("基础 Land Sprite",landSprite,typeof(SpriteRenderer),true);
            else land=(Tilemap)EditorGUILayout.ObjectField("基础 Land Tilemap",land,typeof(Tilemap),true);
            water=(Tilemap)EditorGUILayout.ObjectField("排除 Water（可选）",water,typeof(Tilemap),true);
            way=(Tilemap)EditorGUILayout.ObjectField("排除 / 趋向 Way",way,typeof(Tilemap),true);
            mountain=(Tilemap)EditorGUILayout.ObjectField("排除 Mountain",mountain,typeof(Tilemap),true);
            output=(Tilemap)EditorGUILayout.ObjectField("重建 ObjectDown",output,typeof(Tilemap),true);
            if(EditorGUI.EndChangeCheck())Clear();
            if(GUILayout.Button("将当前选中 Tilemap 设为输出层")){var selected=Selection.activeGameObject?Selection.activeGameObject.GetComponent<Tilemap>():null;if(selected){Clear();output=selected;}else message="请先选择一个 Tilemap。";}
            EditorGUILayout.HelpBox("有效区域 = Land − Water − Way − Mountain。Land 可为 Sprite 矩形：输出格中心位于矩形内即有效（不按透明像素）。排除层按 Tile 占用判断并与输出层对齐。",MessageType.Info);
            if(profile)
            {
                var so=new SerializedObject(profile);so.Update();EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(so.FindProperty("maximum"),new GUIContent("最大总数量"));
                EditorGUILayout.PropertyField(so.FindProperty("proportions"),new GUIContent("三级比例 X/Y/Z"));
                EditorGUILayout.PropertyField(so.FindProperty("spacing"),new GUIContent("周围空格圈数（至少1）"));
                EditorGUILayout.PropertyField(so.FindProperty("seed"),new GUIContent("随机种子"));
                EditorGUILayout.PropertyField(so.FindProperty("roadBias"),new GUIContent("道路密度趋向"));
                if(so.FindProperty("roadBias").boolValue)
                {
                    EditorGUILayout.PropertyField(so.FindProperty("influence"),new GUIContent("衰减距离（格）"));
                    EditorGUILayout.PropertyField(so.FindProperty("farDensity"),new GUIContent("远处最低密度"));
                    EditorGUILayout.PropertyField(so.FindProperty("falloff"),new GUIContent("距离衰减曲线（0近/1远）"));
                }
                if(EditorGUI.EndChangeCheck())
                {
                    so.FindProperty("maximum").intValue=Mathf.Max(0,so.FindProperty("maximum").intValue);
                    so.FindProperty("spacing").intValue=Mathf.Clamp(so.FindProperty("spacing").intValue,1,10000);
                    so.FindProperty("influence").floatValue=Mathf.Max(1,so.FindProperty("influence").floatValue);
                    var weights=so.FindProperty("proportions").vector3Value;so.FindProperty("proportions").vector3Value=Vector3.Max(Vector3.zero,weights);
                    so.ApplyModifiedProperties();Clear();
                }
                else so.ApplyModifiedProperties();
                if(GUILayout.Button("保存生成参数"))AssetDatabase.SaveAssetIfDirty(profile);
            }
            heatmap=EditorGUILayout.Toggle("显示有效区域密度热力图",heatmap);
            EditorGUILayout.HelpBox("应用会清空输出层全部 Tile（包括手工摆放内容）并重建。预览不会清空真实内容；每次重建可整体撤销。最低间距适用于所有等级，不限制离山体或道路边缘的距离。",MessageType.Warning);
            using(new EditorGUI.DisabledScope(!profile||rebuilding))
            {
                if(GUILayout.Button("生成预览（不写入地图）",GUILayout.Height(30)))BuildPreview();
                using(new EditorGUI.DisabledScope(preview==null))
                {
                    var old=GUI.backgroundColor;GUI.backgroundColor=new Color(.9f,.65f,.35f);
                    if(GUILayout.Button("清空输出层并应用预览",GUILayout.Height(30)))Apply();GUI.backgroundColor=old;
                }
            }
            if(GUILayout.Button("清除预览"))Clear();
            if(preview!=null)
            {
                EditorGUILayout.LabelField($"有效格：{preview.valid.Count}　密度候选：{preview.candidates}");
                EditorGUILayout.LabelField($"实际摆放：{preview.positions.Count} / {profile.maximum}");
                EditorGUILayout.LabelField($"1级 {preview.counts[0]}　2级 {preview.counts[1]}　3级 {preview.counts[2]}");
                if(preview.positions.Count<profile.maximum)EditorGUILayout.HelpBox("受有效区域、道路密度单次筛选及最小间距限制，未达到最大数量；不会反复补抽凑数。",MessageType.Info);
            }
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        private void Bind()
        {
            var stage=UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
            Transform root=stage!=null?stage.prefabContentsRoot.transform:null;
            if(!root && Selection.activeGameObject){var grid=Selection.activeGameObject.GetComponentInParent<Grid>();root=grid?grid.transform:Selection.activeGameObject.transform;}
            Bind(root);
        }
        private void Bind(Transform root)
        {
            Clear();land=water=way=mountain=output=null;landSprite=null;
            if(!root){message="请选择地图 Grid/Tilemap，或打开地图 Prefab。";Repaint();return;}
            var maps=root.GetComponentsInChildren<Tilemap>(true);bool duplicate=false;
            Func<string,Tilemap> find=name=>{var matches=maps.Where(m=>string.Equals(m.name,name,StringComparison.OrdinalIgnoreCase)).ToArray();if(matches.Length>1)duplicate=true;return matches.Length==1?matches[0]:null;};
            land=find("Land");water=find("Water");way=find("Way");mountain=find("Mountain");output=find("ObjectDown");
            var stageForRoot=UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(root.gameObject);
            var searchRoot=stageForRoot!=null?stageForRoot.prefabContentsRoot.transform:root.root;
            var spriteMatches=searchRoot.GetComponentsInChildren<SpriteRenderer>(true).Where(s=>string.Equals(s.name,"Land",StringComparison.OrdinalIgnoreCase)).ToArray();
            landSprite=spriteMatches.Length==1?spriteMatches[0]:null;if(spriteMatches.Length>1)duplicate=true;
            if(landSprite && land){duplicate=true;landSprite=null;land=null;}
            spriteBase=landSprite!=null || !land;
            message=duplicate?"存在同名图层/基础区域，未绑定歧义目标，请手动指定。":!land&&!landSprite?"未找到 Land Tilemap 或 SpriteRenderer；请手动指定基础区域。":"已按名称绑定，请核对对象后预览。";
            Repaint();
        }
        private void BuildPreview()
        {
            Clear();rebuilding=true;
            try
            {
                preview=ArtDecorationGenerator.Generate(profile,spriteBase?null:land,water,way,mountain,output,spriteBase?landSprite:null);previewTarget=output;
                for(int i=0;i<preview.positions.Count;i++){output.SetEditorPreviewTile(preview.positions[i],preview.tiles[i]);output.SetEditorPreviewColor(preview.positions[i],Color.white);output.SetEditorPreviewTransformMatrix(preview.positions[i],Matrix4x4.identity);}
                message="预览已生成。蓝→黄→红表示密度由低到高。真实旧装饰仍保留到应用时；预览不自动保存地图。";SceneView.RepaintAll();
            }
            catch(Exception ex){Clear();message=ex.Message;}
            finally{rebuilding=false;}
        }
        private void Apply()
        {
            try
            {
                var fresh=ArtDecorationGenerator.Generate(profile,spriteBase?null:land,water,way,mountain,output,spriteBase?landSprite:null);
                if(previewTarget!=output||!fresh.positions.SequenceEqual(preview.positions)||!fresh.tiles.SequenceEqual(preview.tiles)||!fresh.valid.SequenceEqual(preview.valid)||!fresh.density.SequenceEqual(preview.density))
                {Clear();message="配置或来源地图已改变，请重新生成预览后应用。";return;}
                if(!EditorUtility.DisplayDialog("清空并重建装饰层", "将清空 "+output.name+" 的全部 Tile，包括手动内容。仅修改此层，可撤销。是否继续？","清空并重建","取消"))return;
                var result=preview;Clear();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
                ArtDecorationGenerator.Apply(result,output);Undo.CollapseUndoOperations(group);
                message="已重建 "+result.positions.Count+" 个装饰。请检查并自行保存场景 / Prefab；可撤销本次重建。";
            }
            catch(Exception ex){message=ex.Message;}
        }
        private void DrawScene(SceneView view)
        {
            if(!heatmap||preview==null||!previewTarget)return;
            int stride=Mathf.Max(1,Mathf.CeilToInt(preview.valid.Count/4000f));
            for(int i=0;i<preview.valid.Count;i+=stride)
            {
                var p=preview.valid[i];var t=previewTarget;var corners=new[]{t.CellToWorld(p),t.CellToWorld(p+Vector3Int.right),t.CellToWorld(p+Vector3Int.right+Vector3Int.up),t.CellToWorld(p+Vector3Int.up)};
                var color=Color.Lerp(Color.blue,Color.red,preview.density[i]);color.a=.17f;Handles.DrawSolidRectangleWithOutline(corners,color,Color.clear);
            }
        }
    }
}
