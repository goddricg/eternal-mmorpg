"""Verify the immutable 008-B1 delivery. Copy only exact approved 128 px PNGs and normalized data."""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import shutil
import tempfile
import zipfile
from PIL import Image

ID = "Adventure_Male_001"
SHA = "5519FE4EA42CB52586C752ACA82CEABDE9238CC22BB1AC2DABB16ED7A5DBC8CC"
INDEX_SHA = "6e64e2fbbabb3a4974bf8daffa34971a4d71e3f7140d532d312a13868121d3e2"
ROOT = Path(__file__).resolve().parents[1]
DEST = ROOT / "Client/Assets/Resources" / ID
SOURCE = "Characters/" + ID + "/"
DIRECTIONS = "South SouthWest West NorthWest North NorthEast East SouthEast".split()
SOCKETS = "root_sole neck_joint head_crown main_hand_r off_hand_l back_mount".split()


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def require(value, reason):
    if not value:
        raise ValueError(reason)


def verify(pack, staging):
    index = pack.with_name(pack.stem + "_MANIFEST_SHA256.json").read_bytes()
    require(digest(index) == INDEX_SHA.upper(), "Unexpected external manifest")
    manifest = json.loads(index)
    require(pack.stat().st_size == 52921221 and digest(pack.read_bytes()) == SHA == manifest["package_sha256"], "Wrong ZIP")
    with zipfile.ZipFile(pack) as z:
        names = z.namelist()
        require(z.testzip() is None and len(names) == len(set(n.casefold() for n in names)) == 237, "CRC, count or collision")
        files = manifest["files"]
        require(len(files) == 237 and set(names) == {e["path"] for e in files}, "Manifest coverage")
        for e in files:
            n = e["path"]
            path = PurePosixPath(n)
            require(not path.is_absolute() and ".." not in path.parts and "\\" not in n and ":" not in n, n)
            data = z.read(n)
            require(len(data) == e["bytes"] and digest(data) == e["sha256"], n)
        print("PASS 237/237 archive entries and hashes")
        def metadata(name):
            doc = json.loads(z.read(SOURCE + name))
            require(doc["character_id"] == ID, name)
            return doc

        anim = metadata("Metadata/" + ID + "_animation_metadata.json")
        rig = metadata("Rig/25D_Rig_And_Socket_Spec.json")
        align = metadata("Metadata/layer_alignment_metadata.json")
        require(anim["directions_order"] == DIRECTIONS and anim["directions_unique"] == DIRECTIONS[:5], "Direction order")
        require(anim["directions_mirrored"] == dict(zip(DIRECTIONS[5:], DIRECTIONS[3:0:-1])), "Mirror")
        require(anim["frame_size_px"] == [128,128] and anim["ppu"] == align["ppu"] == 64 and
                anim["pivot"] == align["pivot"] == [0.5,0] and anim["filter_mode"] == "Point" and
                anim["color_mode"] == "RGBA32", "Sprite settings")
        out = dict(character=ID, archiveSHA256=SHA, visualMaster="SAN_APPROVED_DIRECT_25D",
                   legacy3DProportions="NOT_LOCKED", frameSize=128, ppu=64, pivot=[0.5,0], soleY=128,
                   targetHeight=125, frontWidth=52, format="RGBA32", filter="Point", mipmaps=False,
                   compression="None", sourceRows=DIRECTIONS[:5], sectorRows=[0,1,2,3,4,3,2,1],
                   sectorFlip=[False,True,True,True,False,False,False,False], animations=[],
                   socketNames=SOCKETS, anchors=[], layers=[], paperdoll="SouthNeutralOnly")
        for clip, count, fps in [("Idle",4,4), ("Walk",6,9)]:
            a = anim["animations"][clip]
            sheet = z.read(SOURCE + a["sheet_file"])
            require(digest(sheet) == a["sheet_sha256"] and a["loop"] and
                    (a["frame_count"],a["fps"]) == (count,fps), clip)
            strip = Image.open(io.BytesIO(sheet))
            require(strip.size == (128*count,1024) and strip.mode=="RGBA", clip)
            hashes = []
            for row, direction in enumerate(DIRECTIONS):
                for frame in range(count):
                    name = f"{clip}_{direction}_{frame:02}"
                    data = z.read(SOURCE + f"Sprites/{clip}/Frames/{ID}_{name}.png")
                    image = Image.open(io.BytesIO(data))
                    require(image.mode == "RGBA" and image.size == (128,128) and image.getbbox()[3] == 128, name)
                    require(not any(r>230 and b>230 and g<40 and a for r,g,b,a in image.get_flattened_data()), name+" magenta")
                    x,y = 128*frame,128*row
                    require(image.tobytes()==strip.crop((x,y,x+128,y+128)).tobytes(), name)
                    if row > 4:
                        y = 128*(8-row)
                        require(image.tobytes()==strip.crop((x,y,x+128,y+128)).transpose(Image.Transpose.FLIP_LEFT_RIGHT).tobytes(), name)
                    else:
                        if name=="Idle_South_00":
                            require(image.getbbox()==(38,3,90,128), name)
                        (staging/(name+".png")).write_bytes(data)
                        hashes.append(digest(data))
            out["animations"].append(dict(name=clip,count=count,fps=fps,loop=True,hashes=hashes))
        for direction in DIRECTIONS[:5]:
            group = rig["attachment_sockets_128px"]["unique_directions"][direction]
            for key in SOCKETS:
                xy = group[key]
                if key in ("main_hand_r","off_hand_l"):
                    require(xy == align["weapon_attachment_anchors_128px"][direction][key], key)
                require(all(0<=v<=128 for v in xy), key)
                out["anchors"].append(dict(x=xy[0],y=xy[1]))
        order = [s["slot"] for s in rig["layer_stack_sorting_order"]]
        require(order == align["sorting_order"] and len(align["layers"])==7, "Stack order")
        registered = {}
        for i, layer in enumerate(align["layers"],1):
            name = layer["layer"]
            require(name.startswith(f"{i:02}_"), name)
            data = z.read(SOURCE + f"Sprites_25D/Layers/Registered_128/{ID}_Layer_{name}_128.png")
            image = Image.open(io.BytesIO(data))
            require(image.mode=="RGBA" and image.size==(128,128) and digest(data)==layer["sha256_128"], name)
            require((image.getbbox() is None) == layer["is_empty_socket"] == (i>5), name)
            registered[name] = image
            (staging/(name+".png")).write_bytes(data)
            out["layers"].append(dict(name=name,order=order.index(name),empty=i>5,sha256=digest(data)))
        composite = Image.new("RGBA", (128,128))
        for slot in order[1:]:
            composite = Image.alpha_composite(composite,registered[slot])
        reference = Image.open(io.BytesIO(z.read(SOURCE + f"Sprites_25D/Layers/Registered_128/{ID}_Layer_Recomposed_128.png")))
        require(composite.tobytes()==reference.tobytes(), "South neutral recomposition")
        (staging/"Runtime.json").write_text(json.dumps(out,indent=2)+"\n",encoding="utf8",newline="\n")
        print("PASS 80 source frames, 50 unique-direction exports, 7 layers, 30 anchors")
        return names


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("zip",type=Path)
    parser.add_argument("--import-new",action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        stage = Path(tmp)
        inventory = verify(args.zip,stage)
        if args.import_new:
            require(not DEST.exists(),"Refusing to overwrite runtime assets")
            shutil.copytree(stage,DEST)
        require({x.name for x in stage.iterdir()} == {x.name for x in DEST.iterdir() if x.suffix != ".meta"}, "Unexpected runtime file")
        for x in stage.iterdir():
            actual = (DEST/x.name).read_bytes()
            if x.suffix == ".json":
                actual = actual.replace(b"\r\n",b"\n")
            require(x.read_bytes()==actual, x.name)
        evidence = ROOT/"Builds/008b"
        evidence.mkdir(exist_ok=True,parents=True)
        (evidence/"inventory.txt").write_text("\n".join(inventory)+"\n",encoding="utf8")
        print("PASS runtime matches verified staging directory")
