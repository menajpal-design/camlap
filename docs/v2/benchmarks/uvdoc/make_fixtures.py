"""Generate fabricated Bengali pages only; no personal documents or source imagery."""
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont

W, H = 720, 960
out = Path('fixtures')
out.mkdir(exist_ok=True)
regular = '/usr/share/fonts/truetype/noto/NotoSansBengali-Regular.ttf'
bold = '/usr/share/fonts/truetype/noto/NotoSansBengali-Bold.ttf'
body = ImageFont.truetype(regular, 35, layout_engine=ImageFont.Layout.RAQM)
title = ImageFont.truetype(bold, 46, layout_engine=ImageFont.Layout.RAQM)
text_lines = ['বাংলা দলিল পরীক্ষার নমুনা', 'আবেদন নম্বর ০০১২',
              'আজকের মোট টাকা ১২৫০০', 'এই কপি যাচাই করা হয়েছে',
              'নথির তথ্য অপরিবর্তিত রাখুন', 'সাক্ষরের জন্য নির্ধারিত স্থান']
(out/'ground-truth.txt').write_text('\n'.join(text_lines)+'\n')
base = Image.new('RGB', (W, H), '#515154')
pen = ImageDraw.Draw(base)
pen.rectangle((46, 46, 674, 916), fill='#f4f1e5')
pen.rectangle((65, 70, 654, 895), outline='#b6b0a0', width=2)
for i, text in enumerate(text_lines):
    pen.text((95, 105 + 118*i), text, font=title if i == 0 else body, fill='#20232e', anchor='lt')
# Three known color-coded rulings independently reveal curvature and near-edge clipping.
for y, color in [(194, '#da3329'), (429, '#2567d8'), (663,'#21854a')]:
    pen.line([(95,y),(621,y)], fill=color, width=5)
pen.line([(95,840),(336,840)], fill='#37332e', width=2)
pen.text((500, 835),'VALID',font=ImageFont.truetype(bold, 21),fill='#123952')
base.save(out/'flat.png')
# Legitimate narrow edge witness entirely inside the paper: control for auto-crop.
edge=base.copy()
edge_pen=ImageDraw.Draw(edge)
edge_pen.rectangle((47,261,53,316),fill='#16262d')
edge_pen.line([(47,261),(73,261)],fill='#16262d',width=3)
edge.save(out/'flat_edge.png')

source=np.asarray(base).astype(np.float32)
yy,xx=np.mgrid[0:H,0:W]
u=(xx-46)/(674-46)
v=yy/H
for tag in ['smooth','crease','occluded']:
    t=np.clip(u,0,1)
    if tag=='smooth':
        deformation=66*np.sin(np.pi*t)-18*t
        shade=1-.12*np.exp(-((t-.72)/.16)**2)
    else:
        deformation=77*(1-np.abs(2*t-1)) + 25*(t-.5)
        shade=1-.32*np.exp(-((t-.49)/.06)**2)
    # Exact nonsingular y-back-map; the synthetic hard crease only models
    # an abrupt surface fold, not unseen/inpainted regions.
    ysrc=np.clip(yy-deformation*(.88+.24*v),0,H-1)
    lo=ysrc.astype(int); hi=np.minimum(lo+1,H-1); frac=(ysrc-lo)[...,None]
    warped=np.rint(((1-frac)*source[lo,xx]+frac*source[hi,xx])*shade[...,None])
    im=Image.fromarray(np.clip(warped,0,255).astype(np.uint8))
    if tag=='occluded':
        ImageDraw.Draw(im).polygon([(340,328),(545,320),(557,399),(352,412)],fill='#141418')
    im.save(out/(tag+'.png'))
