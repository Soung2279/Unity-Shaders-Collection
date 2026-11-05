using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;
namespace TilemapArtTools
{
    public static class ArtDecorationGenerator
    {
        public class Result
        {
            public List<Vector3Int> valid=new List<Vector3Int>();
            public List<float> density=new List<float>();
            public List<Vector3Int> positions=new List<Vector3Int>();
            public List<TileBase> tiles=new List<TileBase>();
            public int[] counts=new int[3];
            public int candidates;
        }
        public static HashSet<Vector3Int> Occupied(Tilemap map)
        {
            var set=new HashSet<Vector3Int>(); if(!map)return set;
            var b=map.cellBounds;
            if((long)b.size.x*b.size.y*b.size.z>2000000)throw new InvalidOperationException(map.name+" 的范围超过 200 万格，请先压缩/整理地图范围。");
            foreach(var p in b.allPositionsWithin)if(map.HasTile(p))set.Add(p);
            return set;
        }
        public static void Validate(Tilemap land,Tilemap water,Tilemap way,Tilemap mountain,Tilemap output,SpriteRenderer landSprite=null)
        {
            if((!land&&!landSprite)||!way||!mountain||!output)throw new InvalidOperationException("必须指定 Land、Way、Mountain 和 ObjectDown；Water 可留空。");
            if(UnityEditor.EditorUtility.IsPersistent(output))throw new InvalidOperationException("请打开场景或 Prefab Mode，不允许直接写入 Project 资产。");
            var stage=UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(output.gameObject);
            if(UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(output.gameObject.scene) && stage==null)throw new InvalidOperationException("不允许在 Palette 或普通预览场景生成地图。");
            if(stage!=null && UnityEditor.AssetDatabase.LoadAllAssetsAtPath(stage.assetPath).Any(a=>a is UnityEditor.GridPalette))throw new InvalidOperationException("不允许重建 Palette 本身。");
            var maps=new[]{land,water,way,mountain}.Where(m=>m).ToArray();
            if(maps.Distinct().Count()!=maps.Length||maps.Contains(output))throw new InvalidOperationException("各输入层及输出层必须不同。");
            if(land && landSprite)throw new InvalidOperationException("基础区域只能选择 Tilemap 或 SpriteRenderer 其中一种。");
            if(landSprite && !landSprite.sprite)throw new InvalidOperationException("Land SpriteRenderer 没有 Sprite。");
            var reference=output;
            if(!reference.layoutGrid||reference.layoutGrid.cellLayout!=GridLayout.CellLayout.Rectangle)throw new InvalidOperationException("仅支持对齐的矩形 Grid。");
            foreach(var map in maps.Concat(new[]{output}))
            {
                if(map.layoutGrid!=reference.layoutGrid||map.tileAnchor!=reference.tileAnchor)throw new InvalidOperationException("所有图层必须属于同一 Grid 且 Tile Anchor 一致。");
                for(int i=0;i<16;i++)if(Mathf.Abs(map.transform.localToWorldMatrix[i]-reference.transform.localToWorldMatrix[i])>.0001f)throw new InvalidOperationException("所有图层 Transform 必须对齐。");
            }
        }
        public static HashSet<Vector3Int> SpriteRegion(SpriteRenderer renderer,Tilemap output)
        {
            if(Mathf.Abs(Vector3.Dot(renderer.transform.forward.normalized,output.transform.forward.normalized))<.9999f)
                throw new InvalidOperationException("Land Sprite 平面必须与 Tilemap 平面平行（允许平面内旋转及不同 Z）。");
            var bounds=renderer.drawMode==SpriteDrawMode.Simple?renderer.sprite.bounds:new Bounds(Vector3.zero,new Vector3(renderer.size.x,renderer.size.y,0));
            if(renderer.drawMode!=SpriteDrawMode.Simple)
            {
                var sprite=renderer.sprite;var pivot=sprite.pivot/sprite.rect.size;
                bounds.center=new Vector3((.5f-pivot.x)*renderer.size.x,(.5f-pivot.y)*renderer.size.y,0);
            }
            var center=bounds.center;if(renderer.flipX)center.x=-center.x;if(renderer.flipY)center.y=-center.y;bounds.center=center;
            int minX=int.MaxValue,minY=int.MaxValue,maxX=int.MinValue,maxY=int.MinValue;
            foreach(var corner in new[]{new Vector3(bounds.min.x,bounds.min.y,0),new Vector3(bounds.max.x,bounds.min.y,0),new Vector3(bounds.max.x,bounds.max.y,0),new Vector3(bounds.min.x,bounds.max.y,0)})
            {var cell=output.WorldToCell(renderer.transform.TransformPoint(corner));minX=Math.Min(minX,cell.x);minY=Math.Min(minY,cell.y);maxX=Math.Max(maxX,cell.x);maxY=Math.Max(maxY,cell.y);}
            if((long)(maxX-minX+3)*(maxY-minY+3)>2000000)throw new InvalidOperationException("Land Sprite 格子范围超过 200 万格。");
            var result=new HashSet<Vector3Int>();
            for(int y=minY-1;y<=maxY+1;y++)for(int x=minX-1;x<=maxX+1;x++)
            {
                var cell=new Vector3Int(x,y,0);
                var local=renderer.transform.InverseTransformPoint(output.GetCellCenterWorld(cell));
                if(local.x>=bounds.min.x && local.x<bounds.max.x && local.y>=bounds.min.y && local.y<bounds.max.y)result.Add(cell);
            }
            return result;
        }
        // Exact separable Euclidean distance transform. Obstacles exclude destinations,
        // but do not block propagation of road influence.
        private static void Transform(float[] source,float[] dest,int n)
        {
            int first=Array.FindIndex(source,0,n,v=>v<1e15f);
            if(first<0){for(int i=0;i<n;i++)dest[i]=1e20f;return;}
            var v=new int[n];var z=new float[n+1];int k=0;v[0]=first;z[0]=float.NegativeInfinity;z[1]=float.PositiveInfinity;
            for(int q=first+1;q<n;q++)
            {
                if(source[q]>=1e15f)continue;
                float s;
                while(true){int j=v[k];s=((source[q]+(float)q*q)-(source[j]+(float)j*j))/(2f*(q-j));if(s>z[k]||k==0)break;k--;}
                k++;v[k]=q;z[k]=s;z[k+1]=float.PositiveInfinity;
            }
            k=0;for(int q=0;q<n;q++){while(z[k+1]<q)k++;float d=q-v[k];dest[q]=d*d+source[v[k]];}
        }
        private static float[] Distances(List<Vector3Int> valid,HashSet<Vector3Int> roads,out int minX,out int minY,out int width)
        {
            minX=valid.Min(p=>p.x);minY=valid.Min(p=>p.y);int maxX=valid.Max(p=>p.x),maxY=valid.Max(p=>p.y);
            foreach(var p in roads){minX=Math.Min(minX,p.x);minY=Math.Min(minY,p.y);maxX=Math.Max(maxX,p.x);maxY=Math.Max(maxY,p.y);}
            width=maxX-minX+1;int height=maxY-minY+1;
            if((long)width*height>2000000)throw new InvalidOperationException("道路距离场超过 200 万格，请检查离群 Tile。");
            var data=Enumerable.Repeat(1e20f,width*height).ToArray();foreach(var p in roads)data[(p.y-minY)*width+p.x-minX]=0;
            int length=Math.Max(width,height);var src=new float[length];var dst=new float[length];
            for(int y=0;y<height;y++){Array.Copy(data,y*width,src,0,width);Transform(src,dst,width);Array.Copy(dst,0,data,y*width,width);}
            for(int x=0;x<width;x++){for(int y=0;y<height;y++)src[y]=data[y*width+x];Transform(src,dst,height);for(int y=0;y<height;y++)data[y*width+x]=Mathf.Sqrt(dst[y]);}
            return data;
        }
        public static Result Generate(ArtDecorationProfile settings,Tilemap land,Tilemap water,Tilemap way,Tilemap mountain,Tilemap output,SpriteRenderer landSprite=null)
        {
            Validate(land,water,way,mountain,output,landSprite);
            if(!settings||settings.tiers==null||settings.tiers.Length!=3)throw new InvalidOperationException("请选择完整的三级装饰配置。");
            var assets=settings.tiers.Select(t=>t.tiles.Where(a=>a).Distinct().ToArray()).ToArray();
            var weights=new[]{Math.Max(0,settings.proportions.x),Math.Max(0,settings.proportions.y),Math.Max(0,settings.proportions.z)};
            if(weights.Any(v=>float.IsNaN(v)||float.IsInfinity(v)))throw new InvalidOperationException("等级比例必须是有限数值。");
            if(settings.roadBias && (settings.falloff==null||settings.falloff.length==0))throw new InvalidOperationException("请设置道路距离衰减曲线。");
            for(int i=0;i<3;i++)if(assets[i].Length==0)weights[i]=0;
            float sum=weights.Sum();if(sum<=0)throw new InvalidOperationException("有素材的等级至少需要一个非零比例。");
            for(int i=0;i<3;i++)for(int j=i+1;j<3;j++)if(assets[i].Intersect(assets[j]).Any())throw new InvalidOperationException("同一 Tile 不能登记到多个等级。");
            var roads=Occupied(way);if(settings.roadBias&&roads.Count==0)throw new InvalidOperationException("Way 为空，请添加道路或关闭道路趋向。");
            var valid=landSprite?SpriteRegion(landSprite,output):Occupied(land);valid.ExceptWith(Occupied(water));valid.ExceptWith(roads);valid.ExceptWith(Occupied(mountain));
            if(valid.Any(p=>p.z!=0)||roads.Any(p=>p.z!=0))throw new InvalidOperationException("当前版本要求 Tile 位于单元格 Z=0 平面。");
            var result=new Result();result.valid=valid.OrderBy(p=>p.y).ThenBy(p=>p.x).ToList();if(valid.Count==0)return result;
            int minX=0,minY=0,width=0;float[] distances=settings.roadBias?Distances(result.valid,roads,out minX,out minY,out width):null;
            var random=new System.Random(settings.seed);var ranked=new List<KeyValuePair<Vector3Int,double>>();
            foreach(var p in result.valid)
            {
                float density=1;
                if(settings.roadBias){float t=Mathf.Clamp01(distances[(p.y-minY)*width+p.x-minX]/Mathf.Max(1,settings.influence));density=Mathf.Lerp(Mathf.Clamp01(settings.farDensity),1,Mathf.Clamp01(settings.falloff.Evaluate(t)));}
                result.density.Add(density);
                // One probability trial only: never refill rejected distant cells to hit the cap.
                if(random.NextDouble()>=density)continue;
                ranked.Add(new KeyValuePair<Vector3Int,double>(p,-Math.Log(Math.Max(1e-12,random.NextDouble()))/Math.Max(1e-6,density)));
            }
            result.candidates=ranked.Count;
            int spacing=Math.Max(1,settings.spacing),bucketSize=spacing+1;
            var buckets=new Dictionary<Vector2Int,List<Vector3Int>>();
            foreach(var pair in ranked.OrderBy(k=>k.Value))
            {
                if(result.positions.Count>=Math.Max(0,settings.maximum))break;
                var p=pair.Key;var key=new Vector2Int(Mathf.FloorToInt((float)p.x/bucketSize),Mathf.FloorToInt((float)p.y/bucketSize));bool blocked=false;
                for(int dx=-1;dx<=1&&!blocked;dx++)for(int dy=-1;dy<=1&&!blocked;dy++)if(buckets.TryGetValue(key+new Vector2Int(dx,dy),out var list))foreach(var q in list)if(Math.Abs(p.x-q.x)<=spacing&&Math.Abs(p.y-q.y)<=spacing){blocked=true;break;}
                if(blocked)continue;
                result.positions.Add(p);if(!buckets.TryGetValue(key,out var bucket))buckets[key]=bucket=new List<Vector3Int>();bucket.Add(p);
            }
            int n=result.positions.Count;var fractions=new float[3];
            for(int i=0;i<3;i++){float exact=n*weights[i]/sum;result.counts[i]=(int)Math.Floor(exact);fractions[i]=exact-result.counts[i];}
            int remaining=n-result.counts.Sum();foreach(int i in Enumerable.Range(0,3).OrderByDescending(i=>fractions[i]).Take(remaining))result.counts[i]++;
            var levels=new List<int>();for(int i=0;i<3;i++)for(int j=0;j<result.counts[i];j++)levels.Add(i);
            for(int i=levels.Count-1;i>0;i--){int j=random.Next(i+1);int t=levels[i];levels[i]=levels[j];levels[j]=t;}
            foreach(int level in levels)result.tiles.Add(assets[level][random.Next(assets[level].Length)]);
            return result;
        }
        public static void Apply(Result result,Tilemap output)
        {
            UnityEditor.Undo.RegisterCompleteObjectUndo(output,"重建地图装饰");output.ClearAllTiles();
            var changes=result.positions.Select((p,i)=>new TileChangeData(p,result.tiles[i],Color.white,Matrix4x4.identity)).ToArray();
            output.SetTiles(changes,false);UnityEditor.EditorUtility.SetDirty(output);
        }
    }
}
