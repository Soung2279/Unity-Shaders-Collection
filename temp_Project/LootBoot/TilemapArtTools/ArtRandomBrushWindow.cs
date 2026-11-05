using UnityEditor;
namespace TilemapArtTools
{
    public class ArtRandomBrushWindow : ArtIndependentBrushWindow<ArtRandomTileBrush>
    {
        protected override string BrushTitle => "随机瓦片笔刷";
        protected override void DrawBrush(ArtRandomTileBrush value) => ArtIndependentBrushPanels.DrawRandom(value);
        [MenuItem("Tools/Tilemap Art/随机笔刷面板")]
        public static void Open() => GetWindow<ArtRandomBrushWindow>("随机笔刷");
    }
}
