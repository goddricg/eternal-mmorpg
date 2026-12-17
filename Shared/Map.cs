using System;
using System.Collections.Generic;
using System.Numerics;

namespace Eternal.Shared
{
    public sealed class Map
    {
        public readonly string Id, Destination;
        public readonly Vector2 Limits, Spawn, Gate, Arrival;
        public readonly bool IsSafeZone;
        public const float Radius = 0.85f;

        private Map(string id, float width, float depth, float gateX, string destination, float arrivalX, bool isSafeZone)
        {
            Id = id;
            Limits = new Vector2(width / 2, depth / 2);
            Spawn = Vector2.Zero;
            Gate = new Vector2(gateX, 0);
            Destination = destination;
            Arrival = new Vector2(arrivalX, 0);
            IsSafeZone = isSafeZone;
        }

        public readonly City Network;
        private Map(City city)
        {
            Id=City.Name; Network=city; Spawn=city.spawn;
            Limits=new Vector2(city.x+city.s*city.nx,city.z+city.s*city.nz);
            IsSafeZone=true;
        }
        static Map()
        {
            if(City.Active!=null)((Dictionary<string,Map>)All).Add(City.Name,new Map(City.Active));
        }
        public readonly MarketGrid Grid;
        private Map(MarketGrid grid)
        {
            Grid = grid;
            Id = grid.id;
            Limits = new Vector2(grid.width/2f, grid.depth/2f);
            Spawn = new Vector2(grid.spawn[0],grid.spawn[1]);
            IsSafeZone = grid.safe;
        }

        public bool Clear(Vector2 a, Vector2 b) => Network != null ? Network.Clear(a,b) : Grid == null || Grid.Clear(a,b);
        public bool Contains(Vector2 p) => Math.Abs(p.X) <= Limits.X && Math.Abs(p.Y) <= Limits.Y && Clear(p,p);
        public bool AtGate(Vector2 p) => Destination != null && Vector2.Distance(p, Gate) <= Radius;
        public bool SafeSpawn(Vector2 p) => Contains(p) && !AtGate(p);

        public static readonly IReadOnlyDictionary<string, Map> All = new Dictionary<string, Map>
        {
            [MarketGrid.Name] = new Map(MarketGrid.Load()),
            ["Map_A"] = new Map("Map_A", 12, 10, 4.5f, "Map_B", -2, isSafeZone: true),
            ["Map_B"] = new Map("Map_B", 14, 10, -5.5f, "Map_A", 2, isSafeZone: false)
        };
    }
}
