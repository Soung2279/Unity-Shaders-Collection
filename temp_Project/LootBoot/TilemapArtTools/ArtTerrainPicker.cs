using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TilemapArtTools
{
    public static class ArtTerrainPicker
    {
        public static ArtTerrainProfile[] Matches(ArtTileBrush brush, GameObject palette)
        {
            var tiles=brush.cells.Where(c=>c.tile).Select(c=>c.tile).Distinct().ToArray();
            var all = AssetDatabase.FindAssets("t:ArtTerrainProfile")
                .Select(g=>AssetDatabase.LoadAssetAtPath<ArtTerrainProfile>(AssetDatabase.GUIDToAssetPath(g)));
            return MatchProfiles(all, palette, tiles);
        }
        public static ArtTerrainProfile[] MatchProfiles(System.Collections.Generic.IEnumerable<ArtTerrainProfile> profiles, GameObject palette, UnityEngine.Tilemaps.TileBase[] tiles)
        {
            return profiles.Where(p=>p && p.sourcePalette==palette && tiles.Any(p.Contains)).OrderBy(p=>p.name).ToArray();
        }
        public static void Resolve(ArtTileBrush brush, GameObject palette)
        {
            // Random selection is a candidate-collection operation, not a terrain mode switch.
            if(brush.mode==ArtTileBrush.PaintMode.随机)return;
            // Empty Palette picks can be issued while changing tools. They are not
            // decoration picks and must not discard the terrain needed by Erase.
            if (!brush.cells.Any(c => c.tile)) return;
            brush.registrationChoicePending=false;
            var matches=Matches(brush,palette);
            if(matches.Length==0)
            {
                brush.mode=ArtTileBrush.PaintMode.普通;brush.terrain=null;
                brush.status="当前取样未注册地形，使用普通绘制（装饰不触发封边）。";
                EditorUtility.SetDirty(brush);return;
            }
            if(matches.Length==1){Apply(brush,matches[0]);return;}
            brush.mode=ArtTileBrush.PaintMode.自动封边;brush.registrationChoicePending=true;
            brush.status="取样匹配多个配置，请在弹出菜单中选择；取消后需重新取样。";
            var menu=new GenericMenu();
            foreach(var profile in matches)
            {
                var choice=profile;
                menu.AddItem(new GUIContent(profile.name+" ("+AssetDatabase.GetAssetPath(profile)+")"),false,()=>{if(brush)Apply(brush,choice);});
            }
            menu.ShowAsContext();
        }
        public static void Apply(ArtTileBrush brush, ArtTerrainProfile profile)
        {
            Undo.RecordObject(brush,"取样切换地形配置");brush.terrain=profile;
            brush.mode=ArtTileBrush.PaintMode.自动封边;brush.registrationChoicePending=false;
            brush.status="已选择地形："+profile.name;EditorUtility.SetDirty(brush);SceneView.RepaintAll();
        }
    }
}
