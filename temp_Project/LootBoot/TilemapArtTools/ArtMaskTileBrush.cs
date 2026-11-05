using UnityEngine;
using UnityEditor;
using UnityEditor.Tilemaps;

namespace TilemapArtTools
{
    [CustomGridBrush(false, false, false, "蒙版瓦片笔刷 / Art Mask Brush")]
    public class ArtMaskTileBrush : ArtTileBrush
    {
        public override void Prepare()
        {
            mode = PaintMode.普通;
            terrain = null;
            registrationChoicePending = false;
        }
    }
}
