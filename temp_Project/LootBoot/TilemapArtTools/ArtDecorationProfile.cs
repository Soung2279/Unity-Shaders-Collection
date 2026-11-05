using System;
using UnityEngine;
using UnityEngine.Tilemaps;
namespace TilemapArtTools
{
    [CreateAssetMenu(menuName="Tilemap Art/装饰物配置",fileName="DecorationProfile")]
    public class ArtDecorationProfile : ScriptableObject
    {
        [Serializable] public class Tier { public TileBase[] tiles=Array.Empty<TileBase>(); }
        public GameObject palette;
        public Tier[] tiers={new Tier(),new Tier(),new Tier()};
        [Min(0)] public int maximum=300;
        public Vector3 proportions=new Vector3(60,30,10);
        [Min(1)] public int spacing=1;
        public int seed=12345;
        public bool roadBias=true;
        [Min(1)] public float influence=8;
        [Range(0,1)] public float farDensity=.1f;
        public AnimationCurve falloff=AnimationCurve.EaseInOut(0,1,1,0);
    }
}
