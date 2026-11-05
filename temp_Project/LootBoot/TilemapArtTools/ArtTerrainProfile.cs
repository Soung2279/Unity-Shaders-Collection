using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace TilemapArtTools
{
    [CreateAssetMenu(menuName = "Tilemap Art/地形配置", fileName = "TerrainProfile")]
    public class ArtTerrainProfile : ScriptableObject
    {
        [Serializable] public class Rule
        {
            [Range(0, 255)] public int neighbours;
            public TileBase tile;
        }
        public enum BorderMode { 单块, 多块有序 }
        [Serializable] public class OrderedRule { public int neighbours; public TileBase[] tiles = Array.Empty<TileBase>(); }
        public TileBase orderedCenter;
        public OrderedRule[] orderedRules = Array.Empty<OrderedRule>();
        public TileBase Center(BorderMode mode) => mode == BorderMode.多块有序 ? orderedCenter : center;
        public GameObject sourcePalette;
        public TileBase center;
        public TileBase[] members = Array.Empty<TileBase>();
        public Rule[] rules = Array.Empty<Rule>();
        [TextArea] public string limitations;
        public bool Contains(TileBase tile) => tile != null && (tile == center || tile == orderedCenter || Array.IndexOf(members, tile) >= 0 || Array.Exists(orderedRules, r => r != null && Array.IndexOf(r.tiles, tile) >= 0));
        public static readonly Vector3Int[] Directions = { Vector3Int.up, Vector3Int.right, Vector3Int.down, Vector3Int.left,
            new Vector3Int(1,1,0), new Vector3Int(1,-1,0), new Vector3Int(-1,-1,0), new Vector3Int(-1,1,0) };
        public int Neighbours(Tilemap map, Vector3Int p)
        {
            int mask = 0;
            for (int i = 0; i < 8; i++) if (Contains(map.GetTile(p + Directions[i]))) mask |= 1 << i;
            return Normalize(mask);
        }
        public static int Normalize(int mask)
        {
            for (int i = 0; i < 4; i++)
                if ((mask & (1 << i)) == 0 || (mask & (1 << ((i + 1) % 4))) == 0) mask &= ~(1 << (i + 4));
            return mask;
        }
        public TileBase ResolveOrdered(int mask, int offset, out bool supported)
        {
            if (mask == 255) { supported = orderedCenter != null; return orderedCenter; }
            var rule = Array.Find(orderedRules, r => r != null && r.neighbours == mask);
            supported = rule != null && rule.tiles.Length > 0 && Array.TrueForAll(rule.tiles, t => t != null);
            return supported ? rule.tiles[Math.Abs(offset % rule.tiles.Length)] : orderedCenter;
        }
        public static Vector3Int Previous(int mask) => mask == 110 || mask == 155 ? Vector3Int.left : mask == 55 || mask == 205 ? Vector3Int.up : Vector3Int.zero;
        public TileBase ResolveAt(Func<Vector3Int, TileBase> getTile, Vector3Int p, BorderMode mode, out bool supported)
        {
            Func<Vector3Int,int> maskAt = q => { int m=0; for(int i=0;i<8;i++)if(Contains(getTile(q+Directions[i])))m|=1<<i; return Normalize(m); };
            int mask=maskAt(p);
            if(mode==BorderMode.单块)return Resolve(mask,out supported);
            var step=Previous(mask); int offset=0;
            if(step!=Vector3Int.zero) while(offset<262144 && Contains(getTile(p+step*(offset+1))) && maskAt(p+step*(offset+1))==mask)offset++;
            return ResolveOrdered(mask,offset,out supported);
        }
        public TileBase Resolve(int mask, out bool supported)
        {
            foreach (var rule in rules) if (rule != null && rule.neighbours == mask && rule.tile != null) { supported = true; return rule.tile; }
            supported = false;
            return center;
        }
    }
}
