using Eternal.Shared;

namespace Eternal.Server;

internal static class RedweirCitySave
{
    public static bool IsRedweir(string map) =>
        map == City.Name || (map != null && map.StartsWith(City.Name + "@", StringComparison.Ordinal));

    public static string WireName(string map) => IsRedweir(map) ? City.Name : map;

    public static string Key(string map) => map == City.Name
        ? City.Name + "@" + City.ApprovedHash.Substring(0, 12) : map;

    public static bool CanEnter(string map) =>
        !IsRedweir(map) || (City.Active != null && map == Key(City.Name));
}
