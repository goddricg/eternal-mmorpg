using System;
using System.Globalization;

namespace Eternal.Shared
{
    public sealed class AuthIdentity
    {
        public string AccountId { get; }
        public string Username { get; }

        public AuthIdentity(string accountId, string username)
        {
            AccountId = accountId;
            Username = username;
        }
    }

    public sealed class CharacterSummary
    {
        public string CharacterId { get; }
        public string Name { get; }
        public string MapId { get; }
        public float X { get; }
        public float Z { get; }

        public CharacterSummary(string characterId, string name, string mapId, float x, float z)
        {
            CharacterId = characterId;
            Name = name;
            MapId = mapId;
            X = x;
            Z = z;
        }
    }

    public sealed class WorldEntryNotice
    {
        public int EntityId { get; }
        public string CharacterId { get; }
        public string Name { get; }
        public string MapId { get; }
        public float X { get; }
        public float Z { get; }

        public WorldEntryNotice(int entityId, string characterId, string name, string mapId, float x, float z)
        {
            EntityId = entityId;
            CharacterId = characterId;
            Name = name;
            MapId = mapId;
            X = x;
            Z = z;
        }
    }

    public static class AccountProtocol
    {
        public const int MinNameLength = 3;
        public const int MaxNameLength = 20;
        public const int MinPasswordLength = 6;
        public const int MaxPasswordLength = 64;
        public const int DefaultMaxCharacterSlots = 4;

        // Client -> Server verbs
        public const string RegisterVerb = "REGISTER";
        public const string LoginVerb = "LOGIN";
        public const string LogoutVerb = "LOGOUT";
        public const string CharListVerb = "CHAR_LIST";
        public const string CharCreateVerb = "CHAR_CREATE";
        public const string CharSelectVerb = "CHAR_SELECT";
        public const string EnterWorldVerb = "ENTER_WORLD";
        public const string LeaveWorldVerb = "LEAVE_WORLD";

        // Server -> Client prefixes
        public const string AuthOkPrefix = "AUTH_OK";
        public const string AuthErrPrefix = "AUTH_ERR";
        public const string LogoutOk = "LOGOUT_OK";
        public const string CharListBeginPrefix = "CHAR_LIST_BEGIN";
        public const string CharItemPrefix = "CHAR_ITEM";
        public const string CharListEndPrefix = "CHAR_LIST_END";
        public const string CharCreatedPrefix = "CHAR_CREATED";
        public const string CharSelectedPrefix = "CHAR_SELECTED";
        public const string CharErrPrefix = "CHAR_ERR";
        public const string WorldEnteredPrefix = "WORLD_ENTERED";
        public const string WorldLeft = "WORLD_LEFT";

        // Error codes
        public const string ErrInvalid = "INVALID";
        public const string ErrExists = "EXISTS";
        public const string ErrCredentials = "CREDENTIALS";
        public const string ErrRateLimit = "RATE_LIMIT";
        public const string ErrSlots = "SLOTS";
        public const string ErrUnauthorized = "UNAUTHORIZED";
        public const string ErrInUse = "IN_USE";
        public const string ErrNotSelected = "NOT_SELECTED";
        public const string ErrStorage = "STORAGE";

        public static bool IsValidIdentifier(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < MinNameLength || value.Length > MaxNameLength)
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        public static bool IsValidPassword(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < MinPasswordLength || value.Length > MaxPasswordLength)
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c < 33 || c > 126) return false;
            }
            return true;
        }

        public static string FormatRegister(string username, string password) =>
            $"{RegisterVerb} {username} {password}";

        public static string FormatLogin(string username, string password) =>
            $"{LoginVerb} {username} {password}";

        public static string FormatAuthOk(Guid accountId, string username) =>
            $"{AuthOkPrefix} {accountId:N} {username}";

        public static string FormatAuthErr(string code) => $"{AuthErrPrefix} {code}";

        public static string FormatCharListBegin(int count, int maxSlots) =>
            FormattableString.Invariant($"{CharListBeginPrefix} {count} {maxSlots}");

        public static string FormatCharItem(Guid characterId, string name, string mapId, float x, float z) =>
            FormattableString.Invariant($"{CharItemPrefix} {characterId:N} {name} {mapId} {x:F4} {z:F4}");

        public static string FormatCharListEnd(int count) =>
            FormattableString.Invariant($"{CharListEndPrefix} {count}");

        public static string FormatCharCreated(Guid characterId, string name, string mapId, float x, float z) =>
            FormattableString.Invariant($"{CharCreatedPrefix} {characterId:N} {name} {mapId} {x:F4} {z:F4}");

        public static string FormatCharSelected(Guid characterId, string name, string mapId, float x, float z) =>
            FormattableString.Invariant($"{CharSelectedPrefix} {characterId:N} {name} {mapId} {x:F4} {z:F4}");

        public static string FormatCharErr(string code) => $"{CharErrPrefix} {code}";

        public static string FormatWorldEntered(int entityId, Guid characterId, string name, string mapId, float x, float z) =>
            FormattableString.Invariant($"{WorldEnteredPrefix} {entityId} {characterId:N} {name} {mapId} {x:F4} {z:F4}");

        public static bool TryParseAuthOk(string line, out AuthIdentity identity)
        {
            identity = null;
            var parts = line.Split(' ');
            if (parts.Length != 3 || parts[0] != AuthOkPrefix) return false;
            if (!Guid.TryParseExact(parts[1], "N", out _) || !IsValidIdentifier(parts[2])) return false;
            identity = new AuthIdentity(parts[1], parts[2]);
            return true;
        }

        public static bool TryParseError(string line, string prefix, out string code)
        {
            code = null;
            var parts = line.Split(' ');
            if (parts.Length != 2 || parts[0] != prefix || string.IsNullOrEmpty(parts[1])) return false;
            code = parts[1];
            return true;
        }

        public static bool TryParseCharListBegin(string line, out int count, out int maxSlots)
        {
            count = 0;
            maxSlots = DefaultMaxCharacterSlots;
            var parts = line.Split(' ');
            if (parts.Length != 3 || parts[0] != CharListBeginPrefix) return false;
            return int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out count) &&
                   int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out maxSlots) &&
                   maxSlots > 0;
        }

        public static bool TryParseCharListEnd(string line, out int count)
        {
            count = 0;
            var parts = line.Split(' ');
            if (parts.Length != 2 || parts[0] != CharListEndPrefix) return false;
            return int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out count);
        }

        public static bool TryParseCharacterSummary(string line, string expectedPrefix, out CharacterSummary summary)
        {
            summary = null;
            var parts = line.Split(' ');
            if (parts.Length != 6 || parts[0] != expectedPrefix) return false;
            if (!Guid.TryParseExact(parts[1], "N", out _) ||
                !IsValidIdentifier(parts[2]) ||
                !Map.All.ContainsKey(parts[3]) ||
                !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
                !WorldProtocol.IsFinite(x) || !WorldProtocol.IsFinite(z))
                return false;
            summary = new CharacterSummary(parts[1], parts[2], parts[3], x, z);
            return true;
        }

        public static bool TryParseWorldEntered(string line, out WorldEntryNotice notice)
        {
            notice = null;
            var parts = line.Split(' ');
            if (parts.Length != 7 || parts[0] != WorldEnteredPrefix) return false;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int entityId) || entityId <= 0 ||
                !Guid.TryParseExact(parts[2], "N", out _) ||
                !IsValidIdentifier(parts[3]) ||
                !Map.All.ContainsKey(parts[4]) ||
                !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
                !WorldProtocol.IsFinite(x) || !WorldProtocol.IsFinite(z))
                return false;
            notice = new WorldEntryNotice(entityId, parts[2], parts[3], parts[4], x, z);
            return true;
        }
    }
}
