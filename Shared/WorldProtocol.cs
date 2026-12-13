using System;
using System.Globalization;

namespace Eternal.Shared
{
    public sealed class EntitySnapshot
    {
        public int EntityId { get; }
        public string Tag { get; }
        public string MapId { get; }
        public int Generation { get; }
        public float X { get; }
        public float Z { get; }
        public float TargetX { get; }
        public float TargetZ { get; }
        public bool Moving { get; }
        public long Tick { get; }

        public EntitySnapshot(
            int entityId,
            string tag,
            string mapId,
            int generation,
            float x,
            float z,
            float targetX,
            float targetZ,
            bool moving,
            long tick)
        {
            EntityId = entityId;
            Tag = tag;
            MapId = mapId;
            Generation = generation;
            X = x;
            Z = z;
            TargetX = targetX;
            TargetZ = targetZ;
            Moving = moving;
            Tick = tick;
        }
    }

    public sealed class MapChangeNotice
    {
        public int EntityId { get; }
        public string MapId { get; }
        public int Generation { get; }
        public float X { get; }
        public float Z { get; }
        public long Tick { get; }

        public MapChangeNotice(int entityId, string mapId, int generation, float x, float z, long tick)
        {
            EntityId = entityId;
            MapId = mapId;
            Generation = generation;
            X = x;
            Z = z;
            Tick = tick;
        }
    }

    public sealed class SnapshotHeader
    {
        public long Tick { get; }
        public string MapId { get; }
        public int Generation { get; }
        public int Count { get; }

        public SnapshotHeader(long tick, string mapId, int generation, int count)
        {
            Tick = tick;
            MapId = mapId;
            Generation = generation;
            Count = count;
        }
    }

    public sealed class DespawnNotice
    {
        public int EntityId { get; }
        public string MapId { get; }
        public string Reason { get; }
        public long Tick { get; }

        public DespawnNotice(int entityId, string mapId, string reason, long tick)
        {
            EntityId = entityId;
            MapId = mapId;
            Reason = reason;
            Tick = tick;
        }
    }

    public static class WorldProtocol
    {
        public const string PosPrefix = "POS";
        public const string SelfPrefix = "SELF";
        public const string MapPrefix = "MAP";
        public const string SnapBeginPrefix = "SNAP_BEGIN";
        public const string SnapEndPrefix = "SNAP_END";
        public const string SpawnPrefix = "SPAWN";
        public const string UpdatePrefix = "UPDATE";
        public const string DespawnPrefix = "DESPAWN";

        public const string ReasonMap = "MAP";
        public const string ReasonDisconnect = "DISCONNECT";
        public const string ReasonTimeout = "TIMEOUT";
        public const string ReasonLost = "LOST";
        public const string ReasonInvalid = "INVALID";

        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public static string FormatTag(int entityId, Guid sessionId)
        {
            string shortSession = sessionId.ToString("N").Substring(0, 4);
            return FormattableString.Invariant($"E{entityId}-{shortSession}");
        }

        public static string FormatPos(string mapId, int generation, float x, float z) =>
            FormattableString.Invariant($"{PosPrefix} {mapId} {generation} {x:F4} {z:F4}");

        public static string FormatSelf(
            int entityId, string tag, string mapId, int generation,
            float x, float z, float tx, float tz, bool moving, long tick) =>
            FormattableString.Invariant(
                $"{SelfPrefix} {entityId} {tag} {mapId} {generation} {x:F4} {z:F4} {tx:F4} {tz:F4} {(moving ? 1 : 0)} {tick}");

        public static string FormatMap(int entityId, string mapId, int generation, float x, float z, long tick) =>
            FormattableString.Invariant($"{MapPrefix} {entityId} {mapId} {generation} {x:F4} {z:F4} {tick}");

        public static string FormatSnapBegin(long tick, string mapId, int generation, int count) =>
            FormattableString.Invariant($"{SnapBeginPrefix} {tick} {mapId} {generation} {count}");

        public static string FormatSnapEnd(long tick, string mapId, int generation) =>
            FormattableString.Invariant($"{SnapEndPrefix} {tick} {mapId} {generation}");

        public static string FormatSpawn(
            int entityId, string tag, string mapId,
            float x, float z, float tx, float tz, bool moving, long tick) =>
            FormattableString.Invariant(
                $"{SpawnPrefix} {entityId} {tag} {mapId} {x:F4} {z:F4} {tx:F4} {tz:F4} {(moving ? 1 : 0)} {tick}");

        public static string FormatUpdate(
            int entityId, string mapId,
            float x, float z, float tx, float tz, bool moving, long tick) =>
            FormattableString.Invariant(
                $"{UpdatePrefix} {entityId} {mapId} {x:F4} {z:F4} {tx:F4} {tz:F4} {(moving ? 1 : 0)} {tick}");

        public static string FormatDespawn(int entityId, string mapId, string reason, long tick) =>
            FormattableString.Invariant($"{DespawnPrefix} {entityId} {mapId} {reason} {tick}");

        public static bool TryParseSelf(string line, out EntitySnapshot snapshot)
        {
            snapshot = null;
            var parts = line.Split(' ');
            if (parts.Length != 11 || parts[0] != SelfPrefix) return false;
            if (!TryParsePositiveInt(parts[1], out int id) ||
                string.IsNullOrEmpty(parts[2]) ||
                !Map.All.ContainsKey(parts[3]) ||
                !TryParseNonNegativeInt(parts[4], out int gen) ||
                !TryParseFinite(parts[5], out float x) ||
                !TryParseFinite(parts[6], out float z) ||
                !TryParseFinite(parts[7], out float tx) ||
                !TryParseFinite(parts[8], out float tz) ||
                !TryParseBit(parts[9], out bool moving) ||
                !TryParseNonNegativeLong(parts[10], out long tick))
                return false;
            snapshot = new EntitySnapshot(id, parts[2], parts[3], gen, x, z, tx, tz, moving, tick);
            return true;
        }

        public static bool TryParseMap(string line, out MapChangeNotice notice)
        {
            notice = null;
            var parts = line.Split(' ');
            if (parts.Length != 7 || parts[0] != MapPrefix) return false;
            if (!TryParsePositiveInt(parts[1], out int id) ||
                !Map.All.ContainsKey(parts[2]) ||
                !TryParseNonNegativeInt(parts[3], out int gen) ||
                !TryParseFinite(parts[4], out float x) ||
                !TryParseFinite(parts[5], out float z) ||
                !TryParseNonNegativeLong(parts[6], out long tick))
                return false;
            notice = new MapChangeNotice(id, parts[2], gen, x, z, tick);
            return true;
        }

        public static bool TryParseSnapBegin(string line, out SnapshotHeader header)
        {
            header = null;
            var parts = line.Split(' ');
            if (parts.Length != 5 || parts[0] != SnapBeginPrefix) return false;
            if (!TryParseNonNegativeLong(parts[1], out long tick) ||
                !Map.All.ContainsKey(parts[2]) ||
                !TryParseNonNegativeInt(parts[3], out int gen) ||
                !TryParseNonNegativeInt(parts[4], out int count))
                return false;
            header = new SnapshotHeader(tick, parts[2], gen, count);
            return true;
        }

        public static bool TryParseSnapEnd(string line, out SnapshotHeader header)
        {
            header = null;
            var parts = line.Split(' ');
            if (parts.Length != 4 || parts[0] != SnapEndPrefix) return false;
            if (!TryParseNonNegativeLong(parts[1], out long tick) ||
                !Map.All.ContainsKey(parts[2]) ||
                !TryParseNonNegativeInt(parts[3], out int gen))
                return false;
            header = new SnapshotHeader(tick, parts[2], gen, 0);
            return true;
        }

        public static bool TryParseSpawn(string line, out EntitySnapshot snapshot)
        {
            snapshot = null;
            var parts = line.Split(' ');
            if (parts.Length != 10 || parts[0] != SpawnPrefix) return false;
            if (!TryParsePositiveInt(parts[1], out int id) ||
                string.IsNullOrEmpty(parts[2]) ||
                !Map.All.ContainsKey(parts[3]) ||
                !TryParseFinite(parts[4], out float x) ||
                !TryParseFinite(parts[5], out float z) ||
                !TryParseFinite(parts[6], out float tx) ||
                !TryParseFinite(parts[7], out float tz) ||
                !TryParseBit(parts[8], out bool moving) ||
                !TryParseNonNegativeLong(parts[9], out long tick))
                return false;
            snapshot = new EntitySnapshot(id, parts[2], parts[3], 0, x, z, tx, tz, moving, tick);
            return true;
        }

        public static bool TryParseUpdate(string line, out EntitySnapshot snapshot)
        {
            snapshot = null;
            var parts = line.Split(' ');
            if (parts.Length != 9 || parts[0] != UpdatePrefix) return false;
            if (!TryParsePositiveInt(parts[1], out int id) ||
                !Map.All.ContainsKey(parts[2]) ||
                !TryParseFinite(parts[3], out float x) ||
                !TryParseFinite(parts[4], out float z) ||
                !TryParseFinite(parts[5], out float tx) ||
                !TryParseFinite(parts[6], out float tz) ||
                !TryParseBit(parts[7], out bool moving) ||
                !TryParseNonNegativeLong(parts[8], out long tick))
                return false;
            snapshot = new EntitySnapshot(id, string.Empty, parts[2], 0, x, z, tx, tz, moving, tick);
            return true;
        }

        public static bool TryParseDespawn(string line, out DespawnNotice notice)
        {
            notice = null;
            var parts = line.Split(' ');
            if (parts.Length != 5 || parts[0] != DespawnPrefix) return false;
            if (!TryParsePositiveInt(parts[1], out int id) ||
                !Map.All.ContainsKey(parts[2]) ||
                string.IsNullOrEmpty(parts[3]) ||
                !TryParseNonNegativeLong(parts[4], out long tick))
                return false;
            notice = new DespawnNotice(id, parts[2], parts[3], tick);
            return true;
        }

        private static bool TryParsePositiveInt(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;

        private static bool TryParseNonNegativeInt(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;

        private static bool TryParseNonNegativeLong(string text, out long value) =>
            long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;

        private static bool TryParseFinite(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsFinite(value);

        private static bool TryParseBit(string text, out bool value)
        {
            if (text == "1") { value = true; return true; }
            if (text == "0") { value = false; return true; }
            value = false;
            return false;
        }
    }
}
