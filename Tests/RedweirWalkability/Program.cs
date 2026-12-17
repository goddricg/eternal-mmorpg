using Eternal.Shared;
using System.Numerics;

// Run from repo root with --redweir-gameplay and the real pinned map.
Environment.SetEnvironmentVariable("RE_PROFILE", Path.GetFullPath("Shared/Data/Maps/Redweir_C4b.re003"));
Environment.SetEnvironmentVariable("RE_HASH", City.ApprovedHash);
var city = City.Active ?? throw new InvalidOperationException("Supply --redweir-gameplay");
var map = Map.All[City.Name];
var seen = new bool[city.bits.Length];
var queue = new Queue<int>();
Vector2 Center(int k) => new(city.x + (k % city.nx + .5f) * city.s, city.z + (k / city.nx + .5f) * city.s);
int seed = (int)((city.spawn.X - city.x) / city.s) + city.nx * (int)((city.spawn.Y - city.z) / city.s);
queue.Enqueue(seed);
seen[seed] = true;
int edges = 0, blocked = 0, total = 0;
int[] offsets = { -1, 1, -city.nx, city.nx };
while (queue.TryDequeue(out int k))
{
    foreach (int offset in offsets)
    {
        int n = k + offset;
        if ((uint)n >= (uint)seen.Length || Math.Abs(n % city.nx - k % city.nx) > 1) continue;
        bool walk = (city.bits[n] & 64) != 0;
        if (map.Clear(Center(k), Center(n)) != walk) throw new Exception($"Edge mismatch {k} -> {n}");
        if (!walk) { blocked++; continue; }
        edges++;
        if (seen[n]) continue;
        seen[n] = true;
        queue.Enqueue(n);
    }
}
for (int k = 0; k < seen.Length; k++)
{
    bool expected = (city.bits[k] & 64) != 0;
    if (expected) total++;
    if (seen[k] != expected || map.Contains(Center(k)) != expected || (expected && !city.Reach(Center(k))))
        throw new Exception($"Disconnected or invalid cell {Center(k)}");
}
// Check that diagonal clicks cannot slip between blocked cells at a shared vertex.
int corners = 0;
for (int j = 1; j < city.nz; j++)
for (int i = 1; i < city.nx; i++)
{
    int k = j * city.nx + i;
    void CheckCorner(int a, int b, int sideA, int sideB)
    {
        if (!seen[a] || !seen[b] || (seen[sideA] && seen[sideB])) return;
        if (map.Clear(Center(a), Center(b)) || map.Clear(Center(b), Center(a)))
            throw new Exception($"Diagonal crossing at {i},{j}");
        corners++;
    }
    CheckCorner(k, k - city.nx - 1, k - 1, k - city.nx);
    CheckCorner(k - 1, k - city.nx, k, k - city.nx - 1);
}
if (corners == 0) throw new Exception("No corner cases tested");
Console.WriteLine($"Blocked diagonals checked both ways={corners}");
void Check(string name, Vector2 a, Vector2 b, bool expected)
{
    if (!map.Contains(a) || !map.Contains(b) || map.Clear(a,b) != expected || map.Clear(b,a) != expected)
        throw new Exception(name);
    Console.WriteLine($"{name} {a} <-> {b} allowed={expected}");
}
Check("BR01", new(80,68), new(125,68), true);
Check("BR02", new(95,23), new(125,23), true);
Check("West", new(18,65), new(12,65), true);
Check("South", new(63,8), new(63,21), true);
Check("North", new(162,121), new(162,132), true);
Check("Training courts", new(135,95), new(165,95), true);
Check("River", new(95,45), new(130,45), false);
Check("Fountain", new(50,53), new(80,53), false);
Check("Smithy", new(18,81), new(47,81), false);
if (map.Contains(new(float.NaN, 0)) || map.Contains(new(190, 60)) || map.Contains(new(12, 76)))
    throw new Exception("Invalid, off-map or wall point accepted");
Console.WriteLine($"Reachable={total} directed={edges} blocked={blocked} mismatches=0");
