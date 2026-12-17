using System;
using UnityEngine;

[Serializable] public sealed class RedweirCityLayout {
    public string schema, map, terrainSHA256, designSha256;
    public float scale, W, step;
    public CityRoad[] roads;
    public CityBuilding[] buildings;
    public CityDistrict[] districts;
    public CityControl[] controls;
    public CityBridge[] bridges;
    public CityWater[] waters;
}
[Serializable] public sealed class CityRoad {
    public string id, from, to, district, kind;
    public float netWidth;
    public Vector3[] points;
}
[Serializable] public sealed class CityBuilding {
    public string id, assetId, district, kind, access, frontOrientation;
    public Vector3 center;
    public float yawDeg, height;
    public Vector3[] footprint;
}
[Serializable] public sealed class CityDistrict {
    public string id, name;
    public Vector3[] outline;
}
[Serializable] public sealed class CityControl {
    public string id, kind;
    public Vector3 point;
}
[Serializable] public sealed class CityBridge {
    public string id;
    public string landingWest, landingEast;
    public Vector3[] meshVert;
    public string[] triRoles;
    public float grossWidth;
}
[Serializable] public sealed class CityRing {
    public bool hole;
    public Vector3[] points;
}
[Serializable] public sealed class CityWater {
    public string id;
    public CityRing[] rings;
    public Vector3[] triangles;
}
public sealed class RedweirCityArt : MonoBehaviour {
    public string pinnedProfile;
    public int roadCount, instanceCount, districtCount;
    public float overviewDistance=210;
    public Vector3 overviewCenter;
    public Transform buildingVisuals;
}

