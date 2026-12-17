"""Extract embedded glTF metallic-roughness textures from a verified single-material master."""
from pathlib import Path
from PIL import Image
from io import BytesIO
import json, struct, sys
from pack import pack

def extract(path, out):
    data=path.read_bytes()
    size=struct.unpack_from('<I',data,12)[0]
    doc=json.loads(data[20:20+size])
    mat,=doc['materials']
    pbr=mat['pbrMetallicRoughness']
    print({k:v for k,v in pbr.items() if k.endswith('Factor')})
    for name,entry in [('Base',pbr['baseColorTexture']),('RM',pbr['metallicRoughnessTexture']),('Normal',mat['normalTexture'])]:
        image=doc['images'][doc['textures'][entry['index']]['source']]
        view=doc['bufferViews'][image['bufferView']]
        offset=28+size+view.get('byteOffset',0)
        with Image.open(BytesIO(data[offset:offset+view['byteLength']])) as im:
            print(name,im.size)
            im.thumbnail((2048,2048),Image.Resampling.LANCZOS)
            im.save(out/(name+'.png'))

if __name__=='__main__':
    source,raw,dest=map(Path,sys.argv[1:])
    extract(source,raw)
    dest.mkdir(exist_ok=False)
    pack(raw,dest)
