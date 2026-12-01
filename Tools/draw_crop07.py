"""Render original, grid-authored Crop Defense 07 terrain and character atlases."""
from hashlib import sha256
from pathlib import Path
import json
import math
import random

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
RES = ROOT / "Assets/Resources"
OUT = ROOT / "Evidence/Sprites"
PIVOT = (32, 47)
CELL = 64
NAMES = ("Potato", "Carrot", "Wheat", "Pepper")
ENEMIES = ("Mite", "Gnat", "Shell", "Swarm", "Boss")
STAGES = ("Seed", "Sprout", "Mature")
INK = "#604548"
LEAF = "#46705b"
HERB = "#75a866"
VEIN = "#b3c674"
LIGHT = "#ffe7a5"
WARM = "#ebae69"
DIRT = "#9b6950"

# Outer contour, shade, local color, upper-left light.
PALETTES = (
    ("#795043", "#ad704e", "#d49a5f", "#f0bc79"),
    ("#934738", "#bd583f", "#e77e46", "#ffa65d"),
    ("#825d42", "#bf8a49", "#e5ad52", "#f8d57e"),
    ("#7d3d4a", "#a94b52", "#dc645f", "#f48670"),
    ("#684365", "#9f5376", "#cb718a", "#e395a4"),
    ("#66577d", "#796d9c", "#a08cb5", "#d1b2ce"),
    ("#59465e", "#70516a", "#a96a75", "#d78b92"),
    ("#655274", "#806281", "#ad7895", "#d797b1"),
    ("#55465a", "#76516a", "#a96381", "#e58e9a"),
)

def canvas():
    return Image.new("RGBA", (CELL, CELL))

class Brush:
    def __init__(self, image, x=PIVOT[0], y=PIVOT[1], sx=1, sy=1, flip=1):
        self.image = image
        self.pen = ImageDraw.Draw(image)
        self.x, self.y, self.sx, self.sy = x, y, sx * flip, sy

    def points(self, pairs):
        return [(self.x + round(x*self.sx), self.y + round(y*self.sy)) for x, y in pairs]

    def poly(self, pairs, fill):
        self.pen.polygon(self.points(pairs), fill)

    def line(self, pairs, fill, width=1):
        self.pen.line(self.points(pairs), fill, width=width)

    def box(self, a, b, fill):
        (x1, y1), (x2, y2) = self.points((a, b))
        self.pen.rectangle((min(x1,x2),min(y1,y2),max(x1,x2),max(y1,y2)),fill)

    def dot(self, a, fill):
        self.pen.point(self.points((a,))[0], fill)

def material(brush, palette, outer, shade, upper, glint):
    edge, dark, local, lit = palette
    brush.poly(outer, edge)
    brush.poly(shade, dark)
    brush.poly(upper, local)
    brush.line(glint, lit)

def frond(brush, x, y, side, height, width=5, hue=HERB):
    brush.poly(((x,y),(x+side,y-3),(x+side*width,y-height),(x+side*(width+1),y-height+2),
                (x+side*(width-1),y-2),(x+side*2,y+1)), LEAF)
    brush.line(((x+side*2,y-2),(x+side*(width-1),y-height+2),(x+side*width,y-height+1)),hue)
    brush.dot((x+side*2,y-3),VEIN)

def feet(brush, phase, wide=0):
    front = (1,3,0,-2)[phase] if phase >= 0 else 0
    rear = (-2,0,2,0)[phase] if phase >= 0 else 0
    brush.line(((-4-wide,-3),(-5-wide+rear,-1),(-3-wide+rear,-1)),INK,2)
    brush.line(((4+wide,-3),(5+wide+front,-1),(7+wide+front,-1)),INK,2)
    brush.dot((6+wide+front,-2),WARM)

def potato(brush, stage, phase, attack):
    a=PALETTES[0]
    feet(brush,phase,int(stage==2))
    if stage==1:
        frond(brush,-3,-16,-1,5,5)
        frond(brush,-1,-16,1,6)
    if stage==2:
        frond(brush,-5,-19,-1,7,7)
        frond(brush,-3,-19,1,9,5)
        frond(brush,-6,-18,-1,4,8)
    material(brush,a,
        ((-11,-11),(-9,-15),(-5,-18),(2,-19),(7,-17),(11,-13),(12,-8),(9,-4),(3,-2),(-5,-3),(-9,-5)),
        ((-9,-11),(-7,-15),(-3,-17),(5,-17),(9,-14),(10,-8),(7,-5),(2,-4),(-5,-5),(-8,-7)),
        ((-8,-11),(-6,-14),(-2,-16),(4,-16),(8,-14),(8,-10),(5,-8),(-1,-7),(-7,-8)),
        ((-6,-13),(-3,-15),(2,-15)))
    brush.dot((-5,-9),a[1])
    brush.line(((4,-11),(4,-10)),INK)
    brush.dot((8,-11),INK)
    if stage==2 or attack>0:
        # The same arm braces in the wind-up and leads the shove at impact.
        reach=(0,1,3,8,4,1)[max(0,attack)]
        x=8+reach
        brush.poly(((x-4,-12),(x,-14),(x+3,-11),(x+3,-7),(x-1,-4),(x-4,-6)),a[0])
        brush.poly(((x-3,-10),(x,-12),(x+1,-10),(x+1,-7),(x-1,-6),(x-3,-7)),a[2])
        brush.line(((x-3,-9),(x-1,-10),(x,-9)),a[3])
    elif stage==1:
        brush.line(((-8,-9),(-5,-6),(-1,-5)),a[3])

def carrot(brush, stage, phase, attack):
    a=PALETTES[1]
    feet(brush,phase)
    sway=(0,-2,0,2)[phase] if phase>=0 else attack-2 if attack>0 else 0
    frond(brush,-1,-19,-1,5+sway,4)
    if stage>0:
        frond(brush,-1,-19,1,8-sway,4)
        frond(brush,-2,-19,-1,7,7 if stage==2 else 4)
    if stage==2:
        frond(brush,0,-19,1,6,8)
    material(brush,a,
        ((-8,-18),(-4,-21),(2,-20),(6,-17),(8,-14),(9,-9),(8,-5),(5,-3),(0,-5),(-5,-10),(-8,-14)),
        ((-6,-17),(-3,-19),(2,-18),(5,-15),(7,-11),(7,-7),(5,-5),(0,-7),(-4,-11),(-6,-14)),
        ((-6,-16),(-3,-18),(1,-17),(4,-15),(5,-12),(4,-8),(0,-8),(-4,-12)),
        ((-5,-16),(-3,-17),(0,-16)))
    brush.line(((-5,-12),(-3,-11)),a[1])
    brush.line(((1,-9),(4,-8)),a[3])
    brush.line(((2,-13),(2,-12)),INK)
    brush.dot((6,-12),INK)
    if attack>0 or stage==2:
        arm = ((7,-8),(9,-10),(10,-16),(18,-12),(11,-6),(8,-8))[max(0,attack)]
        brush.line(((3,-9),arm),a[0],2)
        brush.line(((arm[0]-1,arm[1]),(arm[0]+3,arm[1]-2 if attack!=3 else arm[1])),LEAF,2)
        brush.dot((arm[0]+2,arm[1]-1 if attack!=3 else arm[1]),VEIN)
    elif stage==1:
        brush.line(((-4,-10),(-1,-8)),a[3])

def kernels(brush,x,y,side,count,a):
    brush.line(((x,y+9),(x+side,y-2)),a[0])
    for n in range(count):
        at = y+n*3
        hand = side if n%2==0 else -side
        brush.poly(((x,at),(x+hand*3,at-2),(x+hand*4,at),(x+hand*2,at+2),(x,at+2)),a[0])
        brush.line(((x+hand,at),(x+hand*3,at-1)),a[3])

def wheat(brush, stage, phase, attack):
    a=PALETTES[2]
    feet(brush,phase)
    lean=(-1,0,1,1)[phase] if phase>=0 else 1 if attack in (3,4) else 0
    stalk=-3+lean
    if stage==2:
        kernels(brush,stalk-4,-23,-1,4,a)
        kernels(brush,stalk+3,-27,1,5,a)
        kernels(brush,stalk+8,-22,1,3,a)
    elif stage==1:
        kernels(brush,stalk+1,-26,1,5,a)
        frond(brush,stalk,-12,-1,5)
    else:
        kernels(brush,stalk,-21,-1,3,a)
    material(brush,a,
        ((-6,-15),(-2,-18),(2,-18),(6,-14),(8,-9),(6,-4),(2,-2),(-3,-4),(-7,-9)),
        ((-5,-13),(-2,-16),(2,-16),(5,-13),(6,-10),(5,-5),(2,-4),(-3,-5),(-5,-9)),
        ((-5,-13),(-1,-15),(2,-15),(5,-12),(5,-8),(2,-6),(-2,-7),(-4,-9)),
        ((-3,-13),(0,-14),(3,-13)))
    brush.line(((3,-10),(3,-9)),INK)
    brush.dot((6,-10),INK)
    if stage==2:
        brush.line(((-5,-7),(4,-6)),LEAF,2)
        brush.dot((0,-7),VEIN)
    if attack>0:
        aim=((5,-11),(6,-10),(7,-14),(13,-12),(9,-10),(6,-9))[attack]
        brush.line(((1,-8),(5,-10),aim),LEAF,2)
        brush.poly(((aim[0]-2,aim[1]),(aim[0]+2,aim[1]-2),(aim[0]+4,aim[1]),(aim[0]+1,aim[1]+1)),a[3])

def pepper(brush, stage, phase, attack):
    a=PALETTES[3]
    feet(brush,phase,int(stage==2))
    sway=(0,2,1,-1)[phase] if phase>=0 else 0
    frond(brush,-5,-17,-1,5+sway,4)
    if stage>0:
        frond(brush,-5,-17,1,7,5)
    if stage==2:
        frond(brush,-4,-16,-1,3,8)
        frond(brush,-3,-16,1,6+sway,8)
    material(brush,a,
        ((-10,-15),(-7,-19),(-3,-19),(1,-16),(3,-12),(6,-10),(11,-11),(12,-8),(10,-4),(5,-2),(-1,-3),(-6,-6),(-9,-10)),
        ((-8,-14),(-6,-17),(-3,-17),(0,-15),(2,-11),(6,-8),(10,-9),(10,-6),(6,-4),(0,-5),(-5,-7),(-8,-10)),
        ((-8,-14),(-5,-16),(-3,-16),(-1,-14),(0,-10),(3,-8),(8,-7),(7,-5),(2,-5),(-4,-8),(-7,-10)),
        ((-7,-13),(-5,-15),(-3,-15),(-2,-13)))
    brush.line(((-2,-12),(-2,-11)),INK)
    brush.dot((1,-10),INK)
    brush.dot((4,-9),"#ffe49a")
    if stage==2:
        brush.line(((-3,-8),(-1,-7),(3,-6)),a[3])
    if attack>0:
        pos = ((8,-9),(8,-8),(7,-12),(15,-10),(13,-7),(8,-9))[attack]
        brush.poly(((3,-8),pos,(pos[0]-2,pos[1]+3),(5,-6)),a[0])
        if attack in (2,3,4):
            brush.line(((pos[0]-3,pos[1]),pos,(pos[0]+2,pos[1]-1)),a[3])
            brush.dot((pos[0]+4,pos[1]-2),LIGHT)

def beetle(brush, kind, phase, attack):
    a=PALETTES[kind+4]
    front=(1,4,-1,-3)[phase] if phase>=0 else 0
    if kind==1 or kind==3:
        if kind==1:
            warp=front+attack//2
            brush.poly(((-5,-15),(-10,-17+warp),(-15,-22+warp),(-14,-24+warp),
                        (-10,-25+warp),(-6,-23+warp),(0,-17)),a[0])
            brush.poly(((-7,-17),(-11,-19+warp),(-14,-22+warp),(-11,-24+warp),(-7,-23+warp),
                        (-2,-18)),a[2])
            brush.line(((-9,-19+warp),(-12,-22+warp),(-11,-23+warp)),"#dac6d6")
            brush.poly(((0,-17),(4,-24-warp),(9,-27-warp),(12,-26-warp),(12,-23-warp),(5,-16)),a[0])
            brush.line(((3,-18),(6,-23-warp),(10,-25-warp)),"#dac6d6")
        else:
            for side in (-1,1):
                warp=front*side+attack//2
                brush.poly(((side*-6,-15),(side*-6,-20+warp),(side*-1,-23+warp),(side*2,-18+warp),
                            (side*-1,-15)),a[0])
                brush.line(((side*-5,-17),(side*-5,-20+warp),(side*-2,-21+warp)),"#e4bfbd")
            brush.dot((-8,-12),"#edb0ba")
            brush.dot((8,-12),"#edb0ba")
    else:
        for pos in (-10,-6,-2,4):
            wave=front if pos%4==0 else -front
            brush.line(((pos,-9),(pos+wave,-6),(pos+wave+1,-2)),a[0],2)
            brush.dot((pos+wave+1,-2),a[1])
    if kind in (2,4):
        flare=kind==4
        outline=((-13,-11),(-12,-16),(-8,-21),(0,-23),(7,-21),(11,-18),(13,-12),(13,-7),
                 (10,-4),(-1,-3),(-9,-4),(-13,-7))
        material(brush,a,outline,
            ((-12,-12),(-9,-17),(-5,-20),(1,-21),(8,-19),(11,-15),(11,-8),(8,-5),(-3,-5),(-8,-6),(-11,-8)),
            ((-11,-13),(-8,-17),(-4,-19),(1,-20),(7,-18),(9,-15),(9,-11),(4,-8),(-4,-8),(-9,-10)),
            ((-9,-14),(-6,-17),(-2,-18),(1,-18)))
        for x in (-7,-1,5):
            brush.line(((x,-16),(x+2,-13),(x+2,-9)),a[1],2)
            brush.line(((x+1,-17),(x+3,-14)),a[3])
        if flare:
            brush.poly(((-12,-14),(-11,-22),(-7,-25),(-8,-20),(-6,-16)),a[0])
            brush.poly(((7,-20),(10,-26),(13,-28),(12,-22),(12,-17)),a[0])
            brush.line(((11,-24),(12,-26)),LIGHT)
            brush.line(((-10,-22),(-8,-24)),a[3])
            brush.line(((3,-17),(5,-15),(6,-13)),LIGHT)
    else:
        material(brush,a,
            ((-10,-12),(-7,-16),(-2,-18),(4,-17),(8,-14),(11,-10),(9,-5),(5,-3),(-3,-3),(-8,-5),(-10,-8)),
            ((-8,-12),(-5,-15),(-1,-16),(4,-15),(7,-12),(9,-9),(7,-6),(4,-5),(-3,-5),(-7,-7)),
            ((-8,-12),(-5,-14),(-2,-15),(4,-14),(7,-11),(6,-8),(2,-7),(-5,-8)),
            ((-6,-12),(-3,-14),(1,-14)))
        if kind==0:
            brush.line(((-5,-11),(-4,-10),(-4,-8)),a[1])
            brush.dot((-1,-11),a[1])
    eye_x=7 if kind in (2,4) else 5
    brush.box((eye_x,-11),(eye_x+1,-10),LIGHT)
    brush.dot((eye_x+1,-10),INK)
    brush.dot((eye_x+4,-10),LIGHT)
    if attack>0 or kind in (0,2,4):
        stretch=(0,1,2,5,3,0)[attack]
        for y in (-11,-7):
            brush.line(((8,y),(11+stretch,y-1),(13+stretch,y)),a[0],2)
            brush.dot((12+stretch,y),a[3])

ALLIES=(potato,carrot,wheat,pepper)
# Scale is part of each stage's design and the silhouette is separately redrawn.
SCALE=(
    ((.73,.67),(.87,.80),(.94,.79)),
    ((.70,.61),(.82,.76),(.94,.87)),
    ((.74,.7),(.87,.76),(.98,.83)),
    ((.68,.66),(.84,.77),(.96,.85)),
)
HOSTILE=((.91,.78),(.85,.8),(1.04,.83),(.65,.61),(1.44,1.12))

def portrait(index,col):
    belong = index<12
    kind,stage = divmod(index,3) if belong else (index-12,0)
    palette=PALETTES[kind if belong else kind+4]
    sx,sy=SCALE[kind][stage] if belong else HOSTILE[kind]
    phase, attack=-1,0
    x,y=PIVOT
    if 1<=col<=4:
        phase=col-1
        family = kind if belong else 4+kind
        gait = ((0,-1,-2,-1),(0,-2,-2,-1),(-1,0,-1,0),(0,-1,-1,-2),
                (0,-1,0,-1),(-1,-3,-2,-1),(0,0,-1,0),(-1,-2,-3,-2),(0,0,-1,0))[family]
        y += gait[phase]
    elif 5<=col<=9:
        attack=col-4
        direction=1 if belong else -1
        x += direction*(-1,-2,2,1,0)[attack-1]
        sy *= (1,.88,1.08,.96,1)[attack-1]
    elif 10<=col<=11:
        x += (-2 if col==10 else -1)*(1 if belong else -1)
        sy *= .85 if col==10 else .95
    elif 12<=col<=15:
        if col==15:
            frame=canvas()
            brush=Brush(frame)
            for dx,dy in ((-7,-2),(6,-4),(-3,0),(2,-2),(8,0),(-9,-5)):
                brush.dot((dx,dy),palette[2])
            brush.line(((-1,-2),(1,-3),(4,-2)),palette[0])
            return frame
        sy *= (.80,.55,.26)[col-12]
        sx *= (1,.96,.72)[col-12]
    elif 16<=col<=19:
        sy *= (.26,.58,.92,1)[col-16]
        sx *= (.9,1,.97,1)[col-16]
    frame=canvas()
    brush=Brush(frame,x,y,sx,sy,1 if belong else -1)
    if belong:
        ALLIES[kind](brush,stage,phase,attack)
    else:
        beetle(brush,kind,phase,attack)
    fx=Brush(frame)
    if col==19:
        fx.dot((-10,0),WARM)
        fx.dot((9,-1),palette[3])
    if col==9 and not belong:
        fx.dot((-9,-11),palette[3])
    if col in (10,11):
        at=10 if belong else -10
        fx.line(((at-2,-15),(at+1,-16),(at,-13),(at+3,-14)),LIGHT if col==10 else palette[3])
    if col in (12,13,14,16,17,18):
        n=col%4
        for j,(dx,dy) in enumerate(((-8,-2),(8,-2),(-4,-5),(6,-6))):
            px=dx+j*(-n if dx<0 else n)
            py=dy-abs(n-2)
            fx.line(((px,py),(px+1,py-1)),palette[2] if col<16 else WARM)
    return frame

def plot(index,frame):
    kind,stage=divmod(index,3)
    a=PALETTES[kind]
    image=canvas()
    brush=Brush(image,PIVOT[0],PIVOT[1]-(1 if frame==1 else 0))
    brush.poly(((-10,-1),(-5,-4),(4,-4),(9,-2),(8,0),(-8,0)),"#765748")
    brush.line(((-7,-1),(-4,-3),(3,-3),(6,-2)),"#ba8962")
    height=(9,14,20)[stage]
    tilt=(0,-1,2,1)[frame]
    if kind==0:
        if stage>0:
            frond(brush,-1,-5,-1,height-4,7+tilt)
            frond(brush,0,-6,1,height-3,6)
        if stage==2:
            frond(brush,0,-7,-1,height-6,10)
            frond(brush,2,-8,1,height-6,9)
            brush.poly(((1,-4),(3,-8),(8,-8),(10,-5),(8,-2),(3,-2)),a[0])
            brush.line(((3,-5),(5,-7),(8,-6)),a[3])
        brush.poly(((-7,-6),(-5,-9),(-2,-10),(2,-9),(4,-7),(4,-4),(1,-2),(-5,-3)),a[0])
        brush.poly(((-6,-6),(-4,-8),(-1,-9),(2,-7),(2,-5),(0,-4),(-4,-4)),a[2])
        brush.line(((-4,-7),(-2,-8),(0,-7)),a[3])
        brush.dot((0,-5),a[0])
        brush.dot((-4,-5),a[1])
    elif kind==1:
        if stage>0:
            frond(brush,-1,-height+4,-1,6,5+tilt)
            frond(brush,-1,-height+4,1,7,4)
        if stage==2:
            frond(brush,-2,-height+4,-1,9,7)
            frond(brush,-2,-height+4,1,5,7)
        top= -6 if stage==0 else -height+4
        brush.poly(((-8 if stage==0 else -5,top),(-4,top-3),(1,top-2),(3,top+1),(6,-3),(2,-2),(-3,-4)),a[0])
        brush.poly(((-5,top),(-3,top-2),(1,top),(4,-4),(2,-3),(-2,-5)),a[2])
        brush.line(((-4,top),(-3,top-1),(-1,top)),a[3])
        brush.dot((2,-5),a[3])
    elif kind==2:
        if stage==0:
            for x,y in ((-5,-6),(1,-6),(4,-4)):
                brush.poly(((x-3,y),(x,y-3),(x+3,y-2),(x+2,y),(x-1,y+1)),a[0])
                brush.line(((x-1,y),(x+1,y-2)),a[3])
        else:
            brush.line(((0,-2),(0,-8),(tilt,-height)),LEAF)
            kernels(brush,tilt,-height,1,4,a)
            frond(brush,0,-6,-1,5,4)
            if stage==2:
                for dx,dy in ((-6,3),(6,4)):
                    brush.line(((0,-3),(dx,-12+dy),(dx,-height+dy)),LEAF)
                    kernels(brush,dx,-height+dy,int(math.copysign(1,dx)),3,a)
    else:
        if stage>0:
            brush.line(((-2,-3),(-2,-8),(-4,-height+1)),LEAF,2)
            frond(brush,-2,-height+4,-1,6,5+tilt)
            frond(brush,-2,-height+4,1,6,6)
            frond(brush,-2,-8,1,5,8 if stage==2 else 4)
        top=-10 if stage==0 else -height+4
        brush.poly(((-6,top),(-2,top-2),(1,top),(2,top+4),(6,-5),(9,-6),(8,-3),(4,-1),(-1,-3),(-4,-6)),a[0])
        brush.poly(((-5,top),(-2,top-1),(0,top+1),(1,top+4),(4,-5),(7,-5),(5,-3),(2,-3),(-2,-4)),a[2])
        brush.line(((-4,top),(-2,top-1),(-1,top+1)),a[3])
        if stage==2:
            brush.line(((2,-height+6),(5,-height+6),(8,-height+3),(7,-height+1)),a[2],2)
            brush.dot((4,-height+7),a[3])
    if frame>0:
        for x,y in ((-10,-5),(7,-6),(11,-3)):
            brush.dot((x,y-frame),LIGHT if frame==2 else WARM)
    return image



def terrain():
    rng=random.Random(713)
    image=Image.new("RGB",(960,540),"#94b67d")
    pen=ImageDraw.Draw(image)
    grass="#94b67d"
    deep="#86a973"
    dusk="#789c70"
    soft="#a5be83"
    path_shade="#a39775"
    path="#c4b68b"
    path_mid="#b9aa80"
    wheat="#d5c39a"
    wood="#9a785a"
    field="#a58161"

    def polygon(coords,color):
        pen.polygon(coords, fill=color)

    def tree(x,y,s,pine):
        colors=("#708e66","#7b9c69","#90ab72","#a5b87c","#8b7358")
        base, shadow, tone, high, trunk=colors
        def points(a):
            return [(x+round(dx*s),y+round(dy*s)) for dx,dy in a]
        polygon(points(((-12,-2),(-4,-5),(9,-5),(16,-2),(12,2),(0,3),(-9,2))),deep)
        pen.line(points(((0,-14),(0,-2))),trunk,width=max(2,round(s*3)))
        if pine:
            polygon(points(((0,-28),(-8,-16),(-6,-16),(-12,-8),(-7,-6),(5,-6),(10,-10),(5,-15),(7,-16))),base)
            polygon(points(((0,-26),(-5,-17),(-3,-17),(-9,-10),(-6,-8),(1,-8),(3,-16))),tone)
            pen.line(points(((0,-25),(-3,-19),(-5,-17))),high)
            pen.line(points(((-7,-11),(-4,-14),(-2,-15))),high)
        else:
            polygon(points(((-12,-14),(-10,-19),(-5,-22),(-1,-25),(7,-24),(12,-21),(15,-16),(13,-10),(8,-7),(-4,-7),(-11,-10))),base)
            polygon(points(((-11,-14),(-9,-18),(-4,-21),(0,-23),(6,-22),(10,-20),(12,-16),(6,-13),(-4,-12),(-10,-13))),tone)
            polygon(points(((-9,-16),(-5,-20),(-3,-20),(-1,-22),(5,-22),(9,-20),(7,-17),(1,-17),(-3,-15))),shadow)
            pen.line(points(((-5,-18),(0,-21),(5,-21))),high)
            pen.line(points(((7,-15),(10,-16))),tone)

    polygon(((0,0),(960,0),(960,85),(908,47),(774,51),(738,33),(640,57),
        (517,34),(390,65),(304,50),(218,75),(130,64),(52,114),(0,114)),deep)
    polygon(((0,540),(960,540),(960,429),(907,457),(849,448),(752,475),
        (698,461),(592,475),(509,443),(386,483),(311,460),(244,481),
        (151,454),(75,469),(0,443)),deep)
    polygon(((0,140),(56,125),(112,152),(115,184),(69,226),(0,238)),deep)
    polygon(((606,98),(657,84),(716,102),(745,140),(698,165),(646,156),(608,133)),deep)
    polygon(((691,397),(713,377),(759,364),(795,389),(786,421),(733,440),(701,434)),deep)
    polygon(((195,394),(221,367),(272,362),(293,390),(267,424),(221,423)),deep)
    polygon(((495,138),(524,125),(570,132),(591,160),(558,185),(524,178),(503,164)),soft)
    polygon(((48,353),(76,352),(110,371),(125,401),(97,431),(43,415),(21,389)),soft)
    # Wilder southern banks and northern hedge silhouette leave the battle band unbroken.
    for cluster in ((20,35,180,51),(231,13,353,62),(504,4,652,52),(752,6,953,75),
                    (2,48,46,168),(6,420,242,531),(277,471,505,541),(574,485,829,527),
                    (841,443,960,537),(912,97,953,208),(905,377,952,455)):
        x1,y1,x2,y2=cluster
        count=max(3,(x2-x1)//17)
        trees=[]
        for i in range(count):
            x=x1+(x2-x1)*i/max(count-1,1)+rng.randint(-5,5)
            trees.append((x,rng.randint(y1,y2),rng.uniform(.68,1.35),rng.random()<.58))
        for x,y,s,pine in sorted(trees,key=lambda t:t[1]):
            tree(int(x),int(y),s,pine)
    for x,y,s,pine in ((90,92,1.4,True),(119,108,1.1,False),(68,124,.97,True),(102,137,.83,False),
                       (189,146,1.3,False),(163,151,.95,True),(215,132,.67,True),
                       (564,106,1.22,False),(589,116,.93,False),(537,112,.72,True),(752,140,1.15,True),
                       (776,147,.80,False),(847,170,1.20,False),(866,178,.74,True),
                       (129,408,1.07,False),(157,390,.88,True),(116,422,.87,True),(165,427,.8,False),
                       (380,438,1.03,False),(396,454,.70,False),(483,421,.70,True),(514,446,1.13,True),
                       (549,441,.88,False),(785,420,1.05,False),(815,432,1.37,True),(843,423,.8,False)):
        tree(x,y,s,pine)
    for _ in range(900):
        x,y=rng.randrange(960),rng.randrange(540)
        here=image.getpixel((x,y))
        if here not in ((148,182,125),(134,169,115),(165,190,131)):
            continue
        c=rng.choice((deep,soft,deep))
        pen.line((x,y,x+rng.randrange(1,4),y),fill=c)
        if rng.random()<.15:
            pen.point((x+1,y-1),fill=dusk)

    # The farm paths meet the front of the warehouse and the dispatch clearing.
    polygon(((269,268),(300,244),(339,247),(388,251),(436,263),(478,266),(491,288),
             (458,308),(409,305),(371,308),(317,320),(263,319),(239,306),(242,286)),path_shade)
    polygon(((274,268),(299,248),(339,250),(388,254),(435,266),(478,269),(486,286),
             (459,303),(411,301),(366,306),(315,315),(264,315),(244,306),(245,289)),path)
    polygon(((271,238),(292,220),(344,219),(410,221),(451,220),(464,235),(455,245),
             (406,242),(349,244),(316,244),(304,265),(279,271)),path_shade)
    polygon(((274,236),(292,222),(346,222),(413,223),(450,222),(459,234),(452,241),
             (403,239),(348,241),(315,241),(302,260),(281,266)),path)
    # One east-west road. Curved shoulders are decorative and do not form lanes.
    polygon(((246,270),(282,274),(321,274),(365,270),(416,275),(464,273),(535,273),
             (597,269),(650,275),(714,273),(775,274),(831,269),(872,274),(959,269),(959,335),
             (914,336),(874,332),(828,336),(775,335),(718,339),(648,334),(589,339),
             (522,338),(471,332),(408,335),(348,332),(312,335),(275,332),(247,317)),path_shade)
    polygon(((247,274),(284,277),(326,277),(369,274),(416,278),(469,277),(537,276),
             (597,273),(650,278),(714,277),(775,277),(831,273),(872,277),(959,274),(959,331),
             (913,332),(874,329),(828,333),(774,331),(716,335),(648,331),(589,336),
             (520,335),(470,329),(408,331),(348,328),(312,332),(275,328),(248,313)),path)
    for _ in range(455):
        x,y=rng.randrange(242,960),rng.randrange(249,338)
        if image.getpixel((x,y)) == (196,182,139):
            size=rng.choices((1,3,6,11,15),(25,34,25,12,4))[0]
            pen.line((x,y,x+size,y),fill=rng.choice((path_mid,wheat,path_mid)))
            if size>=6 and rng.random()<.29:
                pen.line((x,y-1,x+size-3,y-1),fill=wheat)
    for x in range(270,946,17):
        top=280+round(math.sin(x/21)*2)
        lower=324+round(math.cos(x/22)*2)
        pen.line((x,top,x+rng.randrange(2,8),top),fill=wheat)
        pen.line((x+6,lower,x+rng.randrange(8,17),lower),fill=path_mid)
    # Center dispatch stone details sit off the characters' silhouette.
    for x,y in ((464,279),(473,276),(481,276),(491,279),(464,323),(475,326),(486,326),(496,323)):
        polygon(((x-6,y),(x-4,y-2),(x+4,y-2),(x+7,y),(x+5,y+1),(x-4,y+1)),"#9f9d83")
        pen.line((x-4,y-1,x+3,y-1),fill="#c8c4a2")
    for x in (904,922,940):
        for y in (281,322):
            pen.line((x,y,x+11,y),fill="#998e72")
            pen.line((x+1,y-1,x+9,y-1),fill="#d6c6a0")
    # Field footprint aligns with the actual eight hit rectangles.
    x1,x2,y1,y2=264,456,118,214
    polygon(((x1-3,y1),(x2+2,y1),(x2+3,y2+2),(x1-1,y2+3),(x1-4,y2-1)),"#806951")
    pen.rectangle((x1,y1,x2-1,y2-1),fill=field)
    pen.line((x1+2,y1+1,x2-3,y1+1), fill="#bea17a")
    for y in range(y1+8,y2-2,8):
        pen.line((x1+2,y,x2-3,y),fill="#987458")
        pen.line((x1+3,y+1,x2-3,y+1),fill="#ad8b68")
    for x in (312,360,408):
        for y in range(y1+3,y2-2,5):
            pen.line((x,y,x,y+1),fill="#8b6e56")
    for x in range(x1+2,x2-2,5):
        pen.point((x,166), fill="#826950")
    for _ in range(160):
        x,y=rng.randrange(x1+3,x2-3),rng.randrange(y1+4,y2-2)
        if rng.random()<.70:
            pen.line((x,y,x+rng.randrange(0,4),y),fill=rng.choice((field,wood,"#b5926c")))
    # Fences break at the field and path entrances. No stand-in resource nodes.
    def fence(x,y,posts):
        pen.line((x,y+3,x+posts*13,y+3),fill="#78916a",width=4)
        pen.line((x,y-4,x+posts*13,y-4),fill="#8c6d51",width=2)
        pen.line((x,y,x+posts*13,y),fill="#a7865c",width=2)
        for n in range(posts+1):
            at=x+n*13
            pen.rectangle((at-1,y-7,at+2,y+3),fill="#8a6b54")
            pen.line((at,y-7,at,y+1),fill="#bda076")

    fence(266,106,5)
    fence(389,106,5)
    fence(180,344,5)
    fence(358,351,3)
    fence(714,253,4)
    fence(803,252,4)
    for x,y in ((173,182),(223,237),(259,366),(298,389),(549,388),(598,235),
                (665,188),(530,132),(794,192),(814,381),(871,226),(864,432),(557,402),
                (139,274),(208,156),(454,367),(453,100)):
        for j in range(6):
            u,v=x+rng.randint(-10,10),y+rng.randint(-7,7)
            pen.line((u,v,u,v-3),fill="#769267")
            pen.point((u+1,v-2),fill=rng.choice(("#ecd598","#dba983","#92ae72")))
    # Bare stone and broken stonework identify the pest approach without occupying the lane.
    for x,y in ((908,269),(958,270),(904,342),(953,342)):
        polygon(((x-10,y+2),(x-10,y-6),(x-7,y-9),(x+5,y-9),(x+9,y-5),(x+9,y+2),
                 (x+3,y+5),(x-6,y+5)),"#787762")
        polygon(((x-8,y),(x-8,y-6),(x-3,y-8),(x+5,y-7),(x+7,y-4),(x+6,y)), "#989377")
        pen.line((x-6,y-5,x+4,y-5),fill="#b5aa86")
        pen.line((x-4,y-2,x+7,y-2),fill="#817c65")
        pen.point((x+3,y-6),fill="#d9bd8d")
    # Tiny gravel cuts on the approach, with sparse pale lichen.
    for x,y in ((930,259),(934,343),(900,360),(918,238),(866,359),(942,224),(946,351)):
        polygon(((x-8,y),(x-5,y-5),(x+2,y-6),(x+8,y-2),(x+10,y+1),(x+3,y+4),(x-8,y+2)),"#827f68")
        pen.line((x-6,y-1,x-3,y-4,x+2,y-4,x+5,y-2),fill="#a7a282")
        pen.line((x-2,y+2,x+3,y+3,x+7,y+2),fill="#6e785e")
    return image


def assemble(frames, filename):
    atlas=Image.new("RGBA",(len(frames[0])*CELL,len(frames)*CELL))
    for row,poses in enumerate(frames):
        for col,im in enumerate(poses):
            atlas.paste(im,(col*CELL,row*CELL))
    atlas.save(filename,optimize=True)


def font(size):
    try:
        return ImageFont.truetype("C:/Windows/Fonts/arial.ttf",size)
    except OSError:
        return ImageFont.load_default(size=size)


def board(scene, cols, names, select, title, filename, zoom=2):
    gap=124
    row_height=90
    width=188 + gap*len(cols)
    height=96+row_height*len(scene)
    image=Image.new("RGB",(width,height),"#ecdcb2")
    pen=ImageDraw.Draw(image)
    pen.text((26,16),title,fill="#374d42",font=font(26))
    for j,label in enumerate(cols):
        pen.text((193+gap*j,55),label,fill="#3b5c50",font=font(14))
    for i,(row, name) in enumerate(zip(scene,names)):
        base=87+i*row_height
        pen.rectangle((16,base,width-15,base+row_height-3),fill=("#d9dabc" if i%2==0 else "#bdc9a0"))
        pen.text((28,base+31),name,fill="#374d42",font=font(15))
        for j,k in enumerate(select):
            box=(PIVOT[0]-29,PIVOT[1]-39,PIVOT[0]+29,PIVOT[1]+5)
            icon=row[k].crop(box)
            icon=icon.resize((icon.width*zoom,icon.height*zoom),Image.Resampling.NEAREST)
            x=162+gap*j
            y=base+2
            ground=y+(PIVOT[1]-box[1])*zoom+1
            pen.line((x+25,ground,x+91,ground),fill=("#b4b89a" if i%2==0 else "#a7b691"))
            image.paste(icon,(x,y),icon)
    image.save(filename,optimize=True)


def preview_gif(rows, select, filename, titles, duration):
    frames=[]
    width=620
    labels=ImageFont.truetype("C:/Windows/Fonts/arial.ttf",14)
    for pose in select:
        pic=Image.new("RGB",(width,305),"#d9dabc")
        pen=ImageDraw.Draw(pic)
        pen.line((20,125,width-20,125),fill="#9faf87")
        pen.line((20,275,width-20,275),fill="#9faf87")
        for k,row in enumerate(rows):
            tile=row[pose].resize((192,192),Image.Resampling.NEAREST)
            x= (k%6)*98-32
            y= -18+(k//6)*150
            pic.paste(tile,(x,y),tile)
            pen.text((12+(k%6)*98,130+(k//6)*150),titles[k],font=labels,fill="#374d42")
        frames.append(pic)
    frames[0].save(filename,save_all=True,append_images=frames[1:],duration=duration,loop=0,optimize=False)


def main():
    OUT.mkdir(parents=True,exist_ok=True)
    (RES/"Crop07").mkdir(parents=True,exist_ok=True)
    (RES/"Cozy").mkdir(parents=True,exist_ok=True)
    ani=[[portrait(i,j) for j in range(20)] for i in range(17)]
    plants=[[plot(i,j) for j in range(4)] for i in range(12)]
    art=terrain()
    assemble(ani,RES/"Crop07/Units.png")
    assemble(plants,RES/"Crop07/Crop.png")
    art.save(RES/"Cozy/Integrated.png",optimize=True)
    art.save(OUT/"Integrated_960x540.png",optimize=True)
    old=OUT/"Direct06_Props_Reference.png"
    if old.exists():
        with Image.open(old) as reference:
            previous=reference.convert("RGBA")
            names=("Pancake → Potato", "Bread → Carrot", "Skewer → Wheat", "Soup → Pepper", "Mite", "Gnat")
            rows=[]
            for prop,current in enumerate((0,3,6,9,12,13),10):
                x,y=prop%8*CELL,prop//8*CELL
                cells=[previous.crop((x,y,x+CELL,y+CELL))]
                cells += [ani[j][0] for j in range(current,min(current+3,12))] if current<12 else [ani[current][0],canvas(),canvas()]
                rows.append(cells)
            board(rows,("Direct 06","07 Seed / pest","07 Sprout","07 Mature"),
                  names,range(4),"Native scale comparison · 16 PPU",OUT/"Direct06_Comparison.png")
    names=[f"{name} / {stage}" for name in NAMES for stage in STAGES]+list(ENEMIES)
    fields=[[plants[j][0] for j in range(i,i+3)] for i in range(0,12,3)]
    board(fields,STAGES,NAMES,range(3),"Field crops · 16 pixels per Unity world unit",OUT/"Crop_Stages.png")
    board(ani[:12],("Idle","Move","Wind-up","Impact","Hit","Death","Spawn"),names[:12],(0,2,6,7,10,13,17),
        "Crop allies · actual runtime pose cells",OUT/"Ally_Motion.png")
    board(ani[12:],("Idle","Move","Wind-up","Impact","Hit","Death","Spawn"),names[12:],(0,2,6,7,10,13,17),
        "Pests · actual runtime pose cells",OUT/"Enemy_Motion.png")
    shorts=[f"{s} {i+1}" for s in NAMES for i in range(3)]
    for label,cells,ms in (
        ("Move",range(1,5),[105]*4),
        ("Attack",range(5,10),[100,145,83,105,100]),
        ("Hit_And_Death",(*range(10,16),0),[90,100,96,100,112,160,250]),
        ("Spawn",(*range(16,20),0),[84,84,84,105,290]),
    ):
        preview_gif(ani[:12],cells,OUT/f"Allies_{label}.gif",shorts,ms)
        preview_gif(ani[12:],cells,OUT/f"Enemies_{label}.gif",list(ENEMIES),ms)
    def inspect(frames):
        for row in frames:
            assert len({im.tobytes() for im in row})==len(row)
            for im in row:
                alpha=im.getchannel("A")
                assert {i for i,count in enumerate(alpha.histogram()) if count}=={0,255}
                bounds=alpha.getbbox()
                assert bounds[0]>=2 and bounds[1]>=2 and bounds[2]<=62 and bounds[3]<=62, bounds
        return [[list(im.getchannel("A").getbbox()) for im in row] for row in frames]
    info = {"cell":64,"pivotTopLeft":PIVOT,"ppu":16,"units":names,
            "columns":{"idle":[0],"move":[1,2,3,4],"attack":[5,6,7,8,9],"impact":7,"hit":[10,11],
                       "death":[12,13,14,15],"spawn":[16,17,18,19]},
            "unitBoundsExclusive":inspect(ani),"cropBoundsExclusive":inspect(plants),
            "map":{"px":[960,540],"world":[60,33.75],"plotCenters":[[-12,-9,-6,-3],[5,8]]},
            "sha256":{p.name:sha256(p.read_bytes()).hexdigest() for p in
                     (RES/"Cozy/Integrated.png",RES/"Crop07/Units.png",RES/"Crop07/Crop.png")}}
    (OUT/"ArtMetrics.json").write_text(json.dumps(info,indent=2),encoding="utf-8")


if __name__=="__main__":
    main()
