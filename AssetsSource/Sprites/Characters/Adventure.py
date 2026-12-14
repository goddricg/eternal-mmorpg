"""Original layered pixel drawing. Angle index runs from front through west to back."""
from PIL import Image, ImageDraw
from pathlib import Path

out = Path(__file__).resolve().parents[3]/'Client/Assets/Art/Sprites'
for angle in range(5):
    img = Image.new("RGBA",(128,128))
    d=ImageDraw.Draw(img)
    ink='#331d2b'
    def disk(x,y,w,h,c,edge=ink):
        d.ellipse((x-w,y-h,x+w,y+h),c,edge,2)
    def poly(c,*xy):
        d.polygon(xy,c,ink,2)
    def line(c,w,*xy):
        d.line(xy,c,w)
    rear=angle>2
    side=angle==2
    dx=[0,-8,-16,-8,0][angle]
    for s in (-1,1):
        x=64+s*(5 if side else 9)
        disk(x,97,9,15,'#533849')
        disk(x-1,114,8,11,'#783d32')
        disk(x+dx//4,121,10,6,'#874935')
        line('#db9955',2,x-6,111,x+5,111)
        line('#eda85c',2,x-6,119,x,118)
    poly('#efe2ba',50,51,78,51,84,91,64,95,44,91)
    line('#a29b62',3,47,88,64,91,81,88)
    line('#b69478',3,52,64,49,81)
    line('#713f29',6,48,80,80,80)
    if not rear:
        disk(64+dx//2,80,5,4,'#ffbd47')
        line('#8b4429',4,73+dx//3,59,48,84)
    for s in (-1,1):
        x=64+s*(7 if side else 17)
        if side and s<0:continue
        disk(x,71,7,13,'#f1d5a9')
        disk(x+s*2,86,6,8,'#7d4435')
        line('#df9961',2,x-4,81,x+4,81)
        if s<0:
            disk(x,63,9,7,'#877c99')
            line('#f4dddf',3,x-5,63,x-2,59,x+4,60)
    if rear:
        poly('#a1273f',46,56,82,56,83,80,64,84,45,80)
        line('#f0a34e',2,48,76,65,80,80,77)
    disk(64,56,19,7,'#9e203b')
    line('#f35245',3,49,54,62,57,79,53)
    if not rear:disk(73+dx,57,5,5,'#ffc654')
    disk(64,31,24,24,'#633031')
    if not rear:
        disk(64+dx//2,36,20,17,'#ffcc99')
        for s in (-1,1):
            if side and s<0:continue
            x=64+dx+s*(3 if side else 9)
            disk(x,38,4,6,'#83412c')
            line('#411e28',2,x-4,33,x+4,33)
            d.rectangle((x-2,35,x,37),'white')
            line('#ffce5d',2,x-1,41,x+1,41)
        line('#aa4741',1,62+dx,47,65+dx,47)
    else:
        disk(64,34,24,20,'#743630')
    poly('#864030',44,44,37,34,41,33,32,25,42,24,36,15,48,17,52,7,62,10,59,3,72,9,83,7,81,15,94,17,89,23,96,32,86,31,86,43,78,35,74,25,64,34,63,23,50,33,50,27)
    if side or rear:disk(74,32,14,16,'#7c3830','#7c3830')
    for x,y in [(50,18),(66,14),(78,20)]:
        line('#bc6040',5,x-6,y+5,x,y,x+7,y+2)
        line('#f89c5d',2,x-3,y+2,x,y)
    if angle in (1,3):disk(81,41,4,5,'#d98960')
    img.save(out/f'Adventure{angle}.png')

