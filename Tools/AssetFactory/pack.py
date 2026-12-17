from PIL import Image,ImageOps
from pathlib import Path
import sys,shutil

def pack(root,dest):
    with Image.open(root/'RM.png') as rm:
        metal=rm.getchannel('B')
        smooth=ImageOps.invert(rm.getchannel('G'))
        Image.merge('RGBA',(metal,metal,metal,smooth)).save(dest/'Metallic.png')
    for name in ['Base.png','Normal.png']:
        shutil.copyfile(root/name,dest/name)
if __name__=='__main__':
    pack(*map(Path,sys.argv[1:]))