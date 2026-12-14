using System;
using System.Numerics;
using System.Runtime.Serialization.Json;

namespace Eternal.Shared
{
    public sealed class MarketRegion
    {
        public string kind;
        public float[] bounds;

        // Liang-Barsky clipping, including exact corner contacts.
        public bool Hits(Vector2 a, Vector2 b)
        {
            float lo = 0, hi = 1;
            bool Clip(float p, float d, float min, float max)
            {
                if (d == 0) return p >= min && p <= max;
                float u = (min-p)/d, v = (max-p)/d;
                lo = Math.Max(lo, Math.Min(u,v));
                hi = Math.Min(hi, Math.Max(u,v));
                return lo <= hi;
            }
            return Clip(a.X,b.X-a.X,bounds[0],bounds[2]) && Clip(a.Y,b.Y-a.Y,bounds[1],bounds[3]);
        }
    }

    public sealed class MarketGrid
    {
        public const string Name = "Redweir_MarketSlice";
        public string id;
        public int width, depth;
        public float cellSize;
        public bool safe;
        public float[] spawn;
        public string[] warpGates;
        public MarketRegion[] regions;
        public enum Cell { Walkable, Blocked, Water }
        private Cell[,] cells;
        public Cell At(int x,int z) => cells[x,z];

        public static MarketGrid Load()
        {
            using (var data = typeof(MarketGrid).Assembly.GetManifestResourceStream(Name+".json"))
            {
                var g = (MarketGrid)new DataContractJsonSerializer(typeof(MarketGrid)).ReadObject(data);
                if (g.id != Name || g.cellSize != .5f || g.width <= 0 || g.depth <= 0 ||
                    !g.safe || g.warpGates.Length != 0) throw new InvalidOperationException(Name);
                g.cells = new Cell[(int)(g.width/g.cellSize),(int)(g.depth/g.cellSize)];
                foreach (var region in g.regions)
                {
                    var b = region.bounds;
                    if (b.Length != 4 || b[0]>=b[2] || b[1]>=b[3] ||
                        Array.Exists(b, v => v % g.cellSize != 0)) throw new InvalidOperationException(region.kind);
                    for (int x=(int)((b[0]+g.width/2f)/g.cellSize); x<(b[2]+g.width/2f)/g.cellSize; x++)
                    for (int z=(int)((b[1]+g.depth/2f)/g.cellSize); z<(b[3]+g.depth/2f)/g.cellSize; z++)
                        g.cells[x,z] = region.kind=="water" ? Cell.Water : Cell.Blocked;
                }
                return g;
            }
        }

        public bool Clear(Vector2 a,Vector2 b)
        {
            foreach (var r in regions) if (r.Hits(a,b)) return false;
            return true;
        }
    }
}
