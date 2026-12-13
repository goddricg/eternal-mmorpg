using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Eternal.Shared;

// Each connection owns one player. Advance on demand using only server time.
internal sealed class Player
{
    private Map map = Map.All["Map_A"];
    private Vector2 position, target;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private int generation;
    private const float Speed = 5f;

    public Player()
    {
        foreach (Map area in Map.All.Values)
            if (!area.SafeSpawn(area.Spawn) || !area.Contains(area.Gate) ||
                !Map.All.TryGetValue(area.Destination, out var next) || !next.SafeSpawn(area.Arrival))
                throw new InvalidOperationException($"Invalid map {area.Id}");
        position = target = map.Spawn;
    }

    public string Respond(string request, Guid session)
    {
        Advance(session);
        if (request != "STATE")
        {
            var args = request.Split(' ');
            if (args.Length != 5 || args[0] != "MOVE" || args[1] != map.Id ||
                args[2] != generation.ToString(CultureInfo.InvariantCulture) ||
                !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !float.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
                !map.Contains(new Vector2(x, z))) return "ERROR MOVE";
            target = new Vector2(x, z);
        }
        return FormattableString.Invariant($"POS {map.Id} {generation} {position.X:F4} {position.Y:F4}");
    }

    private void Advance(Guid session)
    {
        float budget = (float)clock.Elapsed.TotalSeconds * Speed;
        clock.Restart();
        // Substeps prevent a long poll gap from skipping a gate.
        while (budget > 0 && position != target)
        {
            var delta = target - position;
            float step = Math.Min(0.1f, budget);
            position = delta.Length() <= step ? target : position + Vector2.Normalize(delta) * step;
            budget -= step;
            if (!map.AtGate(position)) continue;
            position = target = map.Arrival;
            map = Map.All[map.Destination];
            generation++;
            Console.WriteLine($"{DateTime.UtcNow:O} TRANSFER {session:N} {generation} {map.Id}");
        }
    }
}
