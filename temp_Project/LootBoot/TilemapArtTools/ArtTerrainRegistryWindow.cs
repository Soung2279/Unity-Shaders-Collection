using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace TilemapArtTools
{
    public class ArtTerrainRegistryWindow : EditorWindow
    {
        public static readonly int[] Masks = {255,110,205,155,55,38,76,19,137,127,239,191,223};
        public static readonly string[] Labels = {"中心 *","上边 *","右边 *","下边 *","左边 *","左上外角 *","右上外角 *","左下外角 *","右下外角 *","空缺左上内角","空缺右上内角","空缺左下内角","空缺右下内角"};
        [Serializable] private class Sequence { public Object[] tiles = Array.Empty<Object>(); }
        [SerializeField] private Sequence[] sequences = Enumerable.Range(0,13).Select(_=>new Sequence()).ToArray();
        [SerializeField] private ArtTerrainProfile.BorderMode editMode;
        [SerializeField] private GameObject palette;
        [SerializeField] private ArtTerrainProfile profile;
        [SerializeField] private string terrainName = "新地形";
        [SerializeField] private Object[] slots = new Object[13];
        [SerializeField] private List<TileBase> members = new List<TileBase>();
        [SerializeField] private string notes;
        [SerializeField] private bool dirty;
        private List<GameObject> palettes = new List<GameObject>();
        private List<ArtTerrainProfile> profiles = new List<ArtTerrainProfile>();
        private List<TileBase> picked = new List<TileBase>();
        private Vector2 leftScroll, rightScroll;
        private string message;
        [MenuItem("Tools/Tilemap Art/地形注册（按 Palette）")]
        public static void Open() => GetWindow<ArtTerrainRegistryWindow>("地形注册");
        private void OnEnable() { minSize = new Vector2(850, 600); Refresh(); }
        private void Refresh()
        {
            palettes = AssetDatabase.FindAssets("t:GameObject", new[]{"Assets"}).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p=>p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) && AssetDatabase.LoadAllAssetsAtPath(p).Any(a=>a is GridPalette))
                .Select(AssetDatabase.LoadAssetAtPath<GameObject>).OrderBy(p=>p.name).ToList();
            profiles = AssetDatabase.FindAssets("t:ArtTerrainProfile").Select(g=>AssetDatabase.LoadAssetAtPath<ArtTerrainProfile>(AssetDatabase.GUIDToAssetPath(g))).ToList();
        }
        private bool Discard() => !dirty || EditorUtility.DisplayDialog("未保存的地形配置", "切换会丢弃当前注册草稿。是否继续？", "丢弃草稿", "取消");
        public void LoadProfile(ArtTerrainProfile value)
        {
            profile=value; palette=value.sourcePalette; terrainName=value.name; notes=value.limitations;
            slots=new Object[13]; slots[0]=value.center;
            for(int i=1;i<13;i++) slots[i]=value.rules.FirstOrDefault(r=>r!=null && r.neighbours==Masks[i])?.tile;
            sequences=Enumerable.Range(0,13).Select(_=>new Sequence()).ToArray();
            sequences[0].tiles=value.orderedCenter ? new Object[]{value.orderedCenter} : Array.Empty<Object>();
            for(int i=1;i<13;i++) sequences[i].tiles=value.orderedRules.FirstOrDefault(r=>r!=null && r.neighbours==Masks[i])?.tiles.Cast<Object>().ToArray() ?? Array.Empty<Object>();
            members=value.members.Where(t=>t).Distinct().ToList(); dirty=false; picked.Clear(); selected=null; message=null; rightScroll=Vector2.zero;
        }
        private void NewDraft()
        {
            profile=null; slots=new Object[13]; sequences=Enumerable.Range(0,13).Select(_=>new Sequence()).ToArray(); members.Clear(); picked.Clear(); selected=null;
            terrainName=palette ? palette.name.Replace("_Palette", "")+"_Terrain" : "新地形";
            notes=""; dirty=false; message=null; rightScroll=Vector2.zero;
        }
        private void SelectPalette(GameObject value)
        {
            palette=value;
            var first=profiles.Where(p=>p.sourcePalette==value).OrderBy(p=>p.name).FirstOrDefault();
            if(first) LoadProfile(first); else NewDraft();
            leftScroll=Vector2.zero; rightScroll=Vector2.zero;
        }
        private void OnGUI()
        {
            if (!palette && palettes.Count > 0) SelectPalette(palettes[0]);
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField("画风 Palette", GUILayout.Width(85));
            int current = palettes.IndexOf(palette);
            int next = EditorGUILayout.Popup(current, palettes.Select(p => p.name).ToArray());
            if (next != current && next >= 0 && Discard()) SelectPalette(palettes[next]);
            if (GUILayout.Button("刷新", EditorStyles.toolbarButton, GUILayout.Width(55))) Refresh();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(200));
            EditorGUILayout.LabelField("子包围地图", EditorStyles.boldLabel);
            leftScroll=EditorGUILayout.BeginScrollView(leftScroll);
            foreach (var t in profiles.Where(t => t.sourcePalette == palette).OrderBy(t => t.name))
            {
                var old = GUI.backgroundColor;
                if (t == profile) GUI.backgroundColor = new Color(.4f, .75f, 1f);
                if (GUILayout.Button(t.name + (t == profile && dirty ? " *" : ""), GUILayout.Height(34)) && t != profile && Discard()) LoadProfile(t);
                GUI.backgroundColor = old;
            }
            if (palette)
            {
                var old = GUI.backgroundColor;
                if (!profile) GUI.backgroundColor = new Color(.4f, .75f, 1f);
                if (GUILayout.Button("＋ 新建子地图" + (!profile && dirty ? " *" : ""), GUILayout.Height(34)) && Discard()) NewDraft();
                GUI.backgroundColor = old;
            }
            EditorGUILayout.EndScrollView();EditorGUILayout.EndVertical();
            rightScroll=EditorGUILayout.BeginScrollView(rightScroll);
            EditorGUILayout.LabelField(palette ? (profile ? profile.name : "新建子包围地图") : "请在顶部选择 Palette",EditorStyles.boldLabel);
            if(palette)
            {
                EditorGUILayout.HelpBox("每套完整地形单独注册。* 为必填，内角可留空。先在 Tile Palette 用取样工具框选，再点“读取取样”；点击候选缩略图选中后，可填入任意槽位。也可直接拖入 Tile、Sprite 或单 Sprite 图片。",MessageType.Info);
                EditorGUI.BeginChangeCheck(); terrainName=EditorGUILayout.TextField("地形名称",terrainName); if(EditorGUI.EndChangeCheck())dirty=true;
                if(GUILayout.Button("读取当前 Palette 框选取样")) Capture();
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("在 Tile Palette 打开此画板")) GridPaintingState.palette=palette;
                using(new EditorGUI.DisabledScope(picked.Count==0)) if(GUILayout.Button("将全部取样加入连接组（不自动猜边角）")) { members=members.Concat(picked).Distinct().ToList();dirty=true; }
                EditorGUILayout.EndHorizontal();
                DrawCandidates();
                var modeNext=(ArtTerrainProfile.BorderMode)EditorGUILayout.EnumPopup("编辑 / 预览模式",editMode);
                if(modeNext!=editMode) { editMode=modeNext; message="已切换为"+editMode+"：另一模式的配置和未保存草稿均保留。"; GUI.FocusControl(null); }
                EditorGUILayout.HelpBox(editMode==ArtTerrainProfile.BorderMode.单块 ? "单块：每种边角使用一张 Tile。" : "多块有序：上/下边从左到右，左/右边从上到下。直边段循环，短边截取；每段直边重新起序。中心与角各一张。另一模式配置独立保留。",MessageType.Info);
                DrawMapPreview();
                if(editMode==ArtTerrainProfile.BorderMode.单块)
                {
                    EditorGUILayout.LabelField("外轮廓：必填",EditorStyles.boldLabel);
                    DrawRow(5,1,6);DrawRow(4,0,2);DrawRow(7,3,8);
                    EditorGUILayout.LabelField("内凹角：可选（按空缺方向）",EditorStyles.boldLabel);
                    DrawRow(9,10);DrawRow(11,12);
                }
                else DrawOrdered();
                EditorGUI.BeginChangeCheck();notes=EditorGUILayout.TextField("备注 / 素材限制",notes);if(EditorGUI.EndChangeCheck())dirty=true;
                EditorGUILayout.LabelField($"额外连接组成员：{members.Count}（保留已有变体，保存时自动加入所有槽位 Tile）");
                if(GUILayout.Button("清空额外成员（保留槽位对应 Tile）")) {members.Clear();dirty=true;}
                var missing=CurrentMissing();
                EditorGUILayout.HelpBox(missing.Length>0 ? "尚缺："+string.Join("、",missing) : "必填项完整，可以保存。",missing.Length>0?MessageType.Warning:MessageType.Info);
                var old=GUI.backgroundColor;GUI.backgroundColor=missing.Length==0?new Color(.45f,.85f,.5f):new Color(.7f,.7f,.7f);
                using(new EditorGUI.DisabledScope(missing.Length>0)) if(GUILayout.Button(dirty?"保存注册 *":"保存注册")) Save(); GUI.backgroundColor=old;
                using(new EditorGUI.DisabledScope(!profile || dirty))
                    if(GUILayout.Button("将此地形应用到当前 Art Tile Brush"))
                    {
                        if(GridPaintingState.gridBrush is ArtTileBrush brush && !(brush is ArtRandomTileBrush) && !(brush is ArtMaskTileBrush)) {Undo.RecordObject(brush,"选择注册地形");brush.terrain=profile;brush.borderMode=editMode;brush.registrationChoicePending=false;brush.mode=ArtTileBrush.PaintMode.自动封边;EditorUtility.SetDirty(brush);SceneView.RepaintAll();message="已应用。请在原 Palette 取样本地形 Tile 后绘制。";}
                        else message="请先在 Tile Palette 的 Brush 下拉选择 Art Tile Brush。";
                    }
            }
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.Info);
            EditorGUILayout.EndScrollView();EditorGUILayout.EndHorizontal();
        }
        private string[] CurrentMissing()
        {
            if(editMode==ArtTerrainProfile.BorderMode.单块)return MissingRequired(slots);
            return Enumerable.Range(0,13).Where(i=>i<9 ? sequences[i].tiles.Length==0 || sequences[i].tiles.Any(t=>!t) : sequences[i].tiles.Any(t=>!t)).Select(i=>Labels[i]).ToArray();
        }
        private void DrawOrdered()
        {
            for(int i=0;i<13;i++)
            {
                var sequence=sequences[i]; bool edge=i>=1 && i<=4;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(Labels[i]+(edge?"（按显示顺序循环）":""),EditorStyles.boldLabel);
                int count=edge ? Mathf.Clamp(EditorGUILayout.DelayedIntField("序列长度",sequence.tiles.Length),1,64) : i<9 ? 1 : EditorGUILayout.Toggle("配置此内角",sequence.tiles.Length>0)?1:0;
                if(count!=sequence.tiles.Length){Array.Resize(ref sequence.tiles,count);dirty=true;}
                if(edge && GUILayout.Button("从当前框选填入序列（保留重复，横向左→右 / 纵向上→下）"))
                {
                    if(GridPaintingState.palette==palette && GridPaintingState.gridBrush is GridBrush brush)
                    {
                        bool horizontal=i==1||i==3;
                        if((horizontal && (brush.size.y!=1||brush.size.z!=1)) || (!horizontal && (brush.size.x!=1||brush.size.z!=1)))message="请只框选一行（上/下边）或一列（左/右边），不要框选整个地形。";
                        else { var list=new List<Object>(); if(horizontal)for(int x=0;x<brush.size.x;x++)list.Add(brush.cells[brush.GetCellIndex(new Vector3Int(x,0,0))].tile);else for(int y=brush.size.y-1;y>=0;y--)list.Add(brush.cells[brush.GetCellIndex(new Vector3Int(0,y,0))].tile); sequence.tiles=list.ToArray();dirty=true; }
                    } else message="请先在对应 Palette 框选边段。";
                }
                for(int j=0;j<sequence.tiles.Length;j++)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUI.BeginChangeCheck();var value=EditorGUILayout.ObjectField((j+1).ToString(),sequence.tiles[j],typeof(Object),false);
                    if(EditorGUI.EndChangeCheck()){if(!value||value is TileBase||SpriteFrom(value)){sequence.tiles[j]=value;dirty=true;}else message="请选择 Tile、Sprite 或单 Sprite 图片。";}
                    using(new EditorGUI.DisabledScope(!selected))if(GUILayout.Button("← 当前取样",GUILayout.Width(100))){sequence.tiles[j]=selected;dirty=true;}
                    if(j>0 && GUILayout.Button("↑",GUILayout.Width(24))){var swap=sequence.tiles[j-1];sequence.tiles[j-1]=sequence.tiles[j];sequence.tiles[j]=swap;dirty=true;}
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndVertical();
            }
        }
        private Object PreviewSlot(int index,int offset=0)
        {
            if(editMode==ArtTerrainProfile.BorderMode.单块)return slots[index];
            var values=sequences[index].tiles;return values.Length>0?values[offset%values.Length]:null;
        }
        private void DrawMapPreview()
        {
            int width=editMode==ArtTerrainProfile.BorderMode.单块?3:Mathf.Max(1,Mathf.Max(sequences[1].tiles.Length,sequences[3].tiles.Length))+2;
            int height=editMode==ArtTerrainProfile.BorderMode.单块?3:Mathf.Max(1,Mathf.Max(sequences[2].tiles.Length,sequences[4].tiles.Length))+2;
            float mapWidth=Mathf.Max(180,position.width-445);
            float cell=Mathf.Min(48,Mathf.Min(mapWidth/width,280f/height));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(mapWidth));
            EditorGUILayout.LabelField($"拼接预览 {width} × {height}",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("当前模式；空格表示未配置",EditorStyles.miniLabel);
            var area=GUILayoutUtility.GetRect(width*cell,height*cell);
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                int index=y==0?(x==0?5:x==width-1?6:1):y==height-1?(x==0?7:x==width-1?8:3):x==0?4:x==width-1?2:0;
                DrawPreviewCell(new Rect(area.x+x*cell,area.y+y*cell,cell,cell),PreviewSlot(index,index==1||index==3?Mathf.Max(0,x-1):Mathf.Max(0,y-1)));
            }
            EditorGUILayout.EndVertical();
            GUILayout.Space(12);
            EditorGUILayout.BeginVertical(GUILayout.Width(160));
            EditorGUILayout.LabelField("内角预览 2 × 2", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("左上 / 右上；左下 / 右下", EditorStyles.miniLabel);
            const float innerCell = 64f;
            var inner=GUILayoutUtility.GetRect(innerCell*2,innerCell*2);
            for(int corner=0;corner<4;corner++)
            {
                var rect=new Rect(inner.x+(corner%2)*innerCell,inner.y+(corner/2)*innerCell,innerCell,innerCell);
                var tile=PreviewSlot(9+corner);
                DrawPreviewCell(rect,tile);
                if(!tile) GUI.Label(rect,new[]{"左上\n未配置","右上\n未配置","左下\n未配置","右下\n未配置"}[corner],EditorStyles.centeredGreyMiniLabel);
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }
        private static void DrawPreviewCell(Rect rect,Object value)
        {
            EditorGUI.DrawRect(rect,new Color(.19f,.19f,.19f));
            var sprite=value is Tile tile?tile.sprite:SpriteFrom(value);
            if(sprite)
            {
                var r=sprite.rect;var texture=sprite.texture;
                GUI.DrawTextureWithTexCoords(rect,texture,new Rect(r.x/texture.width,r.y/texture.height,r.width/texture.width,r.height/texture.height),true);
            }
            else if(value) { var preview=AssetPreview.GetAssetPreview(value);if(preview)GUI.DrawTexture(rect,preview,ScaleMode.ScaleToFit); }
        }
        private TileBase selected;
        private void DrawCandidates()
        {
            for(int start=0;start<picked.Count;start+=8)
            {
                EditorGUILayout.BeginHorizontal();
                foreach(var tile in picked.Skip(start).Take(8))
                {
                    var old=GUI.backgroundColor; if(selected==tile)GUI.backgroundColor=new Color(.4f,.8f,1f);
                    if(GUILayout.Button(new GUIContent(AssetPreview.GetAssetPreview(tile)??AssetPreview.GetMiniThumbnail(tile),tile.name),GUILayout.Width(50),GUILayout.Height(50)))selected=tile;
                    GUI.backgroundColor=old;
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.LabelField("当前候选："+(selected?selected.name:"未选择"));
        }
        private void DrawRow(params int[] indices)
        {
            EditorGUILayout.BeginHorizontal();
            foreach(int i in indices)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox,GUILayout.MinWidth(145));
                EditorGUILayout.LabelField(Labels[i]);
                EditorGUI.BeginChangeCheck();var value=EditorGUILayout.ObjectField(slots[i],typeof(Object),false,GUILayout.Height(42));
                if(EditorGUI.EndChangeCheck())
                {
                    if(value==null || value is TileBase || SpriteFrom(value)) {slots[i]=value;dirty=true;}
                    else message="请选择 Tile、Sprite 或只有一个 Sprite 的图片；多 Sprite 图集请展开后选具体 Sprite。";
                }
                using(new EditorGUI.DisabledScope(!selected)) if(GUILayout.Button("← 当前取样")) {slots[i]=selected;dirty=true;}
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndHorizontal();
        }
        private void Capture()
        {
            if(GridPaintingState.palette!=palette) {message="当前 Tile Palette 不是顶部选中的画板，请先打开此画板并重新框选取样。";return;}
            if(!(GridPaintingState.gridBrush is GridBrush brush)) {message="当前笔刷不支持读取取样，请选择 Art Tile Brush 或 Default Brush。";return;}
            picked=brush.cells.Where(c=>c.tile).Select(c=>c.tile).Distinct().ToList();selected=picked.FirstOrDefault();
                if(picked.Any(t=>!PaletteTiles(palette).Contains(t))) { message="取样包含不属于此 Palette 的 Tile，请重新从该画板框选取样。"; picked.Clear(); selected=null; return; }
            selected=picked.FirstOrDefault();
            message=picked.Count>0?$"读取 {picked.Count} 张不同 Tile。逐一选中候选，再填入槽位；不会自动推断边角。":"取样为空，请使用 Tile Palette 的取样工具框选瓦片。";
        }
        public static string[] MissingRequired(Object[] values) => Enumerable.Range(0,9).Where(i=>values==null || i>=values.Length || !values[i]).Select(i=>Labels[i]).ToArray();
        public static Sprite SpriteFrom(Object value)
        {
            if(value is Sprite sprite)return sprite;
            if(value is Texture2D)
            {
                var sprites=AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(value)).OfType<Sprite>().ToArray();
                if(sprites.Length==1)return sprites[0];
            }
            return null;
        }
        public static List<TileBase> PaletteTiles(GameObject p)
        {
            var tiles=new HashSet<TileBase>();
            foreach(var map in p.GetComponentsInChildren<Tilemap>(true))
            {var buffer=new TileBase[map.GetUsedTilesCount()];map.GetUsedTilesNonAlloc(buffer);foreach(var t in buffer)if(t)tiles.Add(t);}
            return tiles.ToList();
        }
        private void Save()
        {
            if(CurrentMissing().Length>0)return;
            if(string.IsNullOrWhiteSpace(terrainName)){message="请填写地形名称。";return;}
            var inputs=slots.Concat(sequences.SelectMany(s=>s.tiles)).ToArray();
            var paletteTiles=PaletteTiles(palette);var resolved=new TileBase[inputs.Length];var sprites=new Sprite[inputs.Length];
            for(int i=0;i<inputs.Length;i++)
            {
                if(!inputs[i])continue;
                if(inputs[i] is TileBase tile){resolved[i]=tile;continue;}
                var sprite=SpriteFrom(inputs[i]);if(!sprite){message="无法解析输入："+i;return;}
                var matches=paletteTiles.OfType<Tile>().Where(t=>t.sprite==sprite).ToArray();
                if(matches.Length>1){message="输入 "+i+" 的 Sprite 对应画板内多个 Tile，请直接指定 Tile 资产。";return;}
                if(matches.Length==1)resolved[i]=matches[0];else sprites[i]=sprite;
            }
            if(sprites.Any(s=>s) && !EditorUtility.DisplayDialog("新增 Tile 资产", "部分美术资源未匹配到此 Palette 内已有 Tile。保存时将为它们新建 Tile 资产（不修改原图、原 Palette）。是否继续？", "创建并保存", "取消"))return;
            string path=profile?AssetDatabase.GetAssetPath(profile):EditorUtility.SaveFilePanelInProject("保存地形注册",terrainName,"asset","选择地形配置保存位置");if(string.IsNullOrEmpty(path))return;
            var output=profile?profile:CreateInstance<ArtTerrainProfile>();
            var newTiles=new Dictionary<Sprite,TileBase>();
            for(int i=0;i<inputs.Length;i++)if(sprites[i])
            {
                if(!newTiles.TryGetValue(sprites[i],out var tile))
                {var t=CreateInstance<Tile>();t.sprite=sprites[i];t.colliderType=Tile.ColliderType.None;var tilePath=AssetDatabase.GenerateUniqueAssetPath(System.IO.Path.GetDirectoryName(path).Replace('\\','/')+"/"+sprites[i].name+"_ArtTile.asset");AssetDatabase.CreateAsset(t,tilePath);tile=t;newTiles.Add(sprites[i],tile);}
                resolved[i]=tile;
            }
            Undo.RecordObject(output,"保存地形注册");output.name=terrainName;output.sourcePalette=palette;output.center=resolved[0];
            // Preserve advanced/hand-authored rules outside the thirteen UI slots.
            var rules=output.rules.Where(r=>r!=null && !Masks.Contains(r.neighbours)).ToList();
            for(int i=0;i<13;i++)if(resolved[i])rules.Add(new ArtTerrainProfile.Rule{neighbours=Masks[i],tile=resolved[i]});
            int cursor=13; output.orderedCenter=sequences[0].tiles.Length>0 ? resolved[cursor] : null;
            var ordered=new List<ArtTerrainProfile.OrderedRule>();
            for(int i=0;i<13;i++) { var values=resolved.Skip(cursor).Take(sequences[i].tiles.Length).ToArray(); cursor+=values.Length; if(i>0 && values.Length>0)ordered.Add(new ArtTerrainProfile.OrderedRule{neighbours=Masks[i],tiles=values}); }
            output.orderedRules=ordered.ToArray();
            output.rules=rules.ToArray();output.members=members.Concat(resolved).Where(t=>t).Distinct().ToArray();output.limitations=notes;
            if(!profile)AssetDatabase.CreateAsset(output,path);else EditorUtility.SetDirty(output);
            AssetDatabase.SaveAssetIfDirty(output);LoadProfile(output);Refresh();message="注册已保存，原 Palette 未修改。可点击应用到当前笔刷。";
        }
    }
}
