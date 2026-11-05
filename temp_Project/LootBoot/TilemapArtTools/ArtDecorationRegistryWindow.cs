using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;
namespace TilemapArtTools
{
    public class ArtDecorationRegistryWindow : EditorWindow
    {
        [SerializeField] private GameObject palette;
        [SerializeField] private ArtDecorationProfile profile;
        private List<GameObject> palettes=new List<GameObject>();
        private List<ArtDecorationProfile> profiles=new List<ArtDecorationProfile>();
        private int level;private Vector2 scroll;private string message;
        [MenuItem("Tools/Tilemap Art/装饰物注册（按 Palette）")]
        public static void Open()=>GetWindow<ArtDecorationRegistryWindow>("装饰物注册");
        private void OnEnable(){minSize=new Vector2(650,450);Refresh();}
        private void Refresh()
        {
            palettes=AssetDatabase.FindAssets("t:GameObject",new[]{"Assets"}).Select(AssetDatabase.GUIDToAssetPath).Where(p=>p.EndsWith(".prefab")&&AssetDatabase.LoadAllAssetsAtPath(p).Any(a=>a is GridPalette)).Select(AssetDatabase.LoadAssetAtPath<GameObject>).OrderBy(p=>p.name).ToList();
            profiles=AssetDatabase.FindAssets("t:ArtDecorationProfile").Select(g=>AssetDatabase.LoadAssetAtPath<ArtDecorationProfile>(AssetDatabase.GUIDToAssetPath(g))).ToList();
        }
        private void OnGUI()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            int current=palettes.IndexOf(palette);int next=EditorGUILayout.Popup("画风 Palette",current,palettes.Select(p=>p.name).ToArray());
            if(next!=current&&next>=0){palette=palettes[next];profile=profiles.FirstOrDefault(p=>p.palette==palette);message=null;}
            if(GUILayout.Button("刷新",EditorStyles.toolbarButton,GUILayout.Width(55)))Refresh();EditorGUILayout.EndHorizontal();
            if(!palette){EditorGUILayout.HelpBox("请选择画风 Palette。",MessageType.Info);return;}
            var matches=profiles.Where(p=>p.palette==palette).ToArray();
            if(matches.Length>1)EditorGUILayout.HelpBox("此 Palette 有多份配置，请选择要编辑的一份；生成窗口也需明确指定。",MessageType.Warning);
            if(matches.Length>0){int i=Array.IndexOf(matches,profile);int selected=EditorGUILayout.Popup("装饰配置",Mathf.Max(0,i),matches.Select(p=>p.name).ToArray());profile=matches[selected];}
            if(!profile)
            {
                if(GUILayout.Button("为当前 Palette 创建装饰配置"))
                {
                    var path=EditorUtility.SaveFilePanelInProject("保存装饰配置",palette.name+"_Decorations","asset","每个画风独立配置");
                    if(!string.IsNullOrEmpty(path)){profile=CreateInstance<ArtDecorationProfile>();profile.palette=palette;AssetDatabase.CreateAsset(profile,path);Refresh();}
                }
                return;
            }
            EditorGUILayout.BeginHorizontal();EditorGUILayout.BeginVertical(GUILayout.Width(100));
            for(int i=0;i<3;i++){var old=GUI.backgroundColor;if(level==i)GUI.backgroundColor=new Color(.4f,.75f,1);if(GUILayout.Button((i+1)+" 级装饰",GUILayout.Height(36)))level=i;GUI.backgroundColor=old;}
            EditorGUILayout.EndVertical();scroll=EditorGUILayout.BeginScrollView(scroll);
            if(GUILayout.Button("在 Tile Palette 打开此画板"))GridPaintingState.palette=palette;
            if(GUILayout.Button("从当前 Palette 框选取样加入此等级"))
            {
                if(GridPaintingState.palette!=palette||!(GridPaintingState.gridBrush is GridBrush brush))message="请在对应 Palette 使用取样工具框选。";
                else
                {
                    var tiles=brush.cells.Where(c=>c.tile).Select(c=>c.tile).Distinct().ToArray();var allowed=ArtTerrainRegistryWindow.PaletteTiles(palette);
                    if(tiles.Any(t=>!allowed.Contains(t)))message="取样含不属于此画板的 Tile，请重新取样。";
                    else foreach(var t in tiles)Add(t);
                }
            }
            EditorGUILayout.HelpBox("只登记单个 Tile 资产。等级内去重，跨等级重复会拒绝。修改立即写入配置，点击保存写入磁盘。",MessageType.Info);
            var rect=GUILayoutUtility.GetRect(0,42,GUILayout.ExpandWidth(true));GUI.Box(rect,"拖入 Tile 资产（支持多选）");
            var e=Event.current;if(rect.Contains(e.mousePosition)&&(e.type==EventType.DragUpdated||e.type==EventType.DragPerform))
            {DragAndDrop.visualMode=DragAndDropVisualMode.Copy;if(e.type==EventType.DragPerform){DragAndDrop.AcceptDrag();foreach(var obj in DragAndDrop.objectReferences)if(obj is TileBase tile)Add(tile);else message="仅支持 Tile 资产，不直接登记 Sprite。";}e.Use();}
            var extra=(TileBase)EditorGUILayout.ObjectField("添加 Tile",null,typeof(TileBase),false);if(extra)Add(extra);
            var list=profile.tiers[level].tiles;
            EditorGUILayout.LabelField($"当前等级：{list.Length} 张 Tile",EditorStyles.boldLabel);
            for(int i=0;i<list.Length;i++)
            {
                EditorGUILayout.BeginHorizontal();EditorGUILayout.ObjectField(list[i],typeof(TileBase),false,GUILayout.Height(45));
                if(GUILayout.Button("移除",GUILayout.Width(50))){Undo.RecordObject(profile,"移除装饰 Tile");profile.tiers[level].tiles=list.Where((t,j)=>j!=i).ToArray();EditorUtility.SetDirty(profile);EditorGUILayout.EndHorizontal();break;}
                EditorGUILayout.EndHorizontal();
            }
            if(GUILayout.Button("保存配置"))AssetDatabase.SaveAssetIfDirty(profile);
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.Info);
            EditorGUILayout.EndScrollView();EditorGUILayout.EndHorizontal();
        }
        private void Add(TileBase tile)
        {
            if(!EditorUtility.IsPersistent(tile)){message="只接受 Project 中的 Tile 资产。";return;}
            for(int i=0;i<3;i++)if(i!=level&&profile.tiers[i].tiles.Contains(tile)){message=tile.name+" 已属于 "+(i+1)+" 级，未添加。";return;}
            if(profile.tiers[level].tiles.Contains(tile))return;
            Undo.RecordObject(profile,"登记装饰 Tile");profile.tiers[level].tiles=profile.tiers[level].tiles.Concat(new[]{tile}).ToArray();EditorUtility.SetDirty(profile);message="已登记 "+tile.name;
        }
    }
}
