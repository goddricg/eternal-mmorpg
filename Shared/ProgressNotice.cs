using System;
using System.Globalization;

namespace Eternal.Shared
{
    public sealed class ProgressNotice
    {
        public string CharacterId { get; private set; }
        public int Level { get; private set; }
        public long Exp { get; private set; }
        public int Required { get; private set; }
        public int Gain { get; private set; }
        public int Levels { get; private set; }

        public static bool TryParse(string line, out ProgressNotice result)
        {
            result = null;
            if (!line.StartsWith("EXP ", StringComparison.Ordinal)) return false;
            var p = line.Split(' ');
            if (p.Length != 7 || !Guid.TryParseExact(p[1], "N", out _) ||
                !Number(p[2], out int level) || level < 1 || level > StatCalculator.MaxLevel ||
                !long.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out long exp) ||
                !Number(p[4], out int required) || !Number(p[5], out int gain) ||
                !Number(p[6], out int levels) || levels >= level ||
                (level == StatCalculator.MaxLevel ? required != 0 || exp != 0 : exp >= required))
                return false;
            result = new ProgressNotice { CharacterId = p[1], Level = level, Exp = exp,
                Required = required, Gain = gain, Levels = levels };
            return true;
        }

        private static bool Number(string s, out int value) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
