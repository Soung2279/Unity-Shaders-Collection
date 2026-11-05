using UnityEngine;
using UnityEditor;
using UnityEditor.Tilemaps;

namespace TilemapArtTools
{
    [CustomGridBrush(false, false, false, "随机瓦片笔刷 / Art Random Brush")]
    public class ArtRandomTileBrush : ArtTileBrush
    {
        public override void Prepare()
        {
            mode = PaintMode.随机;
            terrain = null;
            maskEnabled = false;
            registrationChoicePending = false;
        }
    }
}
