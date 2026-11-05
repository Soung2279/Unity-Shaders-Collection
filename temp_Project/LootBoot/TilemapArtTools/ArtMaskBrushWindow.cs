using UnityEditor;
namespace TilemapArtTools
{
    public class ArtMaskBrushWindow : ArtIndependentBrushWindow<ArtMaskTileBrush>
    {
        protected override string BrushTitle => "蒙版瓦片笔刷";
        protected override void DrawBrush(ArtMaskTileBrush value) => ArtIndependentBrushPanels.DrawMask(value);
        [MenuItem("Tools/Tilemap Art/蒙版笔刷面板")]
        public static void Open() => GetWindow<ArtMaskBrushWindow>("蒙版笔刷");
    }
}
