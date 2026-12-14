"""Independent geometry and OCR comparisons on the synthetic fixtures."""
from pathlib import Path
import json, os, subprocess, unicodedata
import numpy as np
from PIL import Image

results=Path('results')
target=Path('fixtures/ground-truth.txt').read_text()
env={**os.environ,'OMP_THREAD_LIMIT':'2'}
def normalized(text):
    return ' '.join(unicodedata.normalize('NFC',text).split())
def cer(a,b):
    prev=list(range(len(b)+1))
    for i,x in enumerate(a,1):
        curr=[i]
        for j,y in enumerate(b,1): curr.append(min(prev[j]+1,curr[-1]+1,prev[j-1]+(x!=y)))
        prev=curr
    return round(prev[-1]/len(a),5)
def ruling(im):
    r,g,b=im.astype(int).transpose(2,0,1)
    red=(r-g>65)&(r-b>70)
    blue=(b-r>70)&(b-g>62)
    green=(g-r>50)&(g-b>25)
    metrics=[]
    for mask in (red,blue,green):
        y,x=np.where(mask)
        assert len(x)>450
        coords=[]
        for indices in np.array_split(np.arange(x.min(),x.max()+1),28):
            xx=np.where((x>=indices[0])&(x<=indices[-1]))[0]
            if len(xx)>8:
                coords.append([np.median(x[xx]), np.median(y[xx])])
        x1,y1=np.array(coords).T
        line=np.polyval(np.polyfit(x1,y1,1),x1)
        metrics.append({'rms_px':round(float(np.sqrt(np.mean((y1-line)**2))),3),
            'covered_columns_pct':round(100*len(np.unique(x))/(x.max()+1-x.min()),2)})
    return metrics
def canonical(xx,yy,kind):
    t=np.clip((xx-46)/(674-46),0,1)
    if kind=='smooth': warp=66*np.sin(np.pi*t)-18*t
    elif kind in ('crease','occluded'): warp=77*(1-np.abs(2*t-1))+25*(t-.5)
    else: warp=np.zeros_like(xx)
    return yy-warp*(.88+.24*yy/960)

def ocr(path, kind, output):
    src=np.asarray(Image.open(path).convert('RGB'))
    gray=np.asarray(Image.open(path).convert('L'))
    r,g,b=src.astype(int).transpose(2,0,1)
    ruler=((r-g>65)&(r-b>70))|((b-r>70)&(b-g>25))|((g-r>50)&(g-b>25))
    if output:
        field=np.load(results/(kind+'-grid.npz'))
        xx,yy=field['gx'],field['gy']
    else:
        yy,xx=np.mgrid[0:src.shape[0],0:src.shape[1]]
    # Mask by the same known *physical* writing ROI, not the same pixel rectangle.
    # Otherwise the model's paper crop/zoom unfairly clips output text in the test.
    canonical_y=canonical(xx,yy,kind)
    writing=(xx>84)&(xx<639)&(canonical_y>94)&(canonical_y<794)
    y,x=np.where(writing)
    cleaned=np.where(writing&~ruler,gray,244).astype(np.uint8)
    cropped=cleaned[y.min():y.max()+1,x.min():x.max()+1]
    dst=results/(path.stem+'-ocr-input.png')
    Image.fromarray(np.pad(cropped,12,constant_values=244)).save(dst)
    raw=subprocess.run(['tesseract',str(dst),'stdout','--tessdata-dir','.','-l','ben+eng','--psm','6'],capture_output=True,timeout=15,check=True,env=env).stdout.decode()
    trans=str.maketrans('০১২৩৪৫৬৭৮৯','0123456789')
    return {'cer':cer(normalized(target),normalized(raw)),
            'id_0012_present':'0012' in raw.translate(trans),
            'amount_12500_present':'12500' in raw.translate(trans),
            'text':raw.strip()}
def dark_pixel_hit(kind, image):
    grid=np.load(results/(kind+'-grid.npz'))
    gx,gy=grid['gx'],grid['gy']
    H,W=image.shape[:2]
    sample_hits=np.zeros((H,W),dtype=bool); margin_hits=np.zeros((H,W),dtype=bool)
    floorx=np.floor(gx).astype(int); floory=np.floor(gy).astype(int)
    dx=gx-floorx; dy=gy-floory
    inner=np.zeros_like(gx,dtype=bool); inner[12:-12,12:-12]=True
    for a,b,weight in [(0,0,(1-dx)*(1-dy)),(1,0,dx*(1-dy)),(0,1,(1-dx)*dy),(1,1,dx*dy)]:
        x,y=floorx+a,floory+b
        ok=(x>=0)&(x<W)&(y>=0)&(y<H)&(weight>.05)
        sample_hits[y[ok],x[ok]]=True
        ok &= inner
        margin_hits[y[ok],x[ok]]=True
    yy,xx=np.mgrid[0:H,0:W]
    y=canonical(xx,yy,kind)
    full_dark=(image.max(axis=2)<66)
    # Report a coarse region for comparison, then exclude the known dark
    # surroundings analytically using the synthetic canonical coordinates.
    loose=full_dark & (yy>=83)&(yy<827)&(xx>=81)&(xx<640)
    main=full_dark & (y>94)&(y<794)&(xx>84)&(xx<639)
    edge=(xx>=47)&(xx<=73)&(yy>=261)&(yy<=316)&full_dark
    safeguard=main | (edge if kind=='flat_edge' else False)
    result={'coarse_dark_sampled_pct':round(float(sample_hits[loose].mean()*100),4),
        'known_writing_sampled_pct':round(float(sample_hits[main].mean()*100),4),
        'marked_content_with_12px_output_margin_pct':round(float(margin_hits[safeguard].mean()*100),4)}
    if kind=='flat_edge':
        result['edge_ink_pixels']=int(edge.sum())
        result['edge_ink_sampled_pct']=round(float(sample_hits[edge].mean()*100),4)
        result['edge_ink_with_12px_output_margin_pct']=round(float(margin_hits[edge].mean()*100),4)
    if kind=='occluded':
        core=(gx>380)&(gx<515)&(gy>343)&(gy<386)
        restored=np.asarray(Image.open(results/(kind+'-output.png')))
        result['occlusion_core_pixels']=int(core.sum())
        result['occlusion_core_still_dark_pct']=round(float((restored[core].max(axis=1)<40).mean()*100),4)
    return result

def printsummary(result):
    for item in result:
        for side in ['before','after']:
            data=item[side]
            print(item['fixture'],side,[v['rms_px'] for v in data['ruling']],
                'CER',data['ocr']['cer'],'ID/amount',data['ocr']['id_0012_present'],data['ocr']['amount_12500_present'])
        print('Dark-pixel coverage:',item['source_ink'])
result=[]
for kind in ('flat','flat_edge','smooth','crease','occluded'):
    a=Path('fixtures')/(kind+'.png');b=results/(kind+'-output.png')
    source=np.asarray(Image.open(a).convert('RGB'))
    result.append({'fixture':kind, 'source_ink':dark_pixel_hit(kind,source),
      'before':{'ruling':ruling(source),'ocr':ocr(a,kind,False)},
      'after':{'ruling':ruling(np.asarray(Image.open(b).convert('RGB'))),'ocr':ocr(b,kind,True)}})
for item in result:
    old=float(np.median([m['rms_px'] for m in item['before']['ruling']]))
    new=float(np.median([m['rms_px'] for m in item['after']['ruling']]))
    reasons=[]
    if old < 3: reasons.append('no initially curved evidence')
    if old-new < 2 or new>old*.65: reasons.append('insufficient straightness gain')
    if max(m['rms_px'] for m in item['after']['ruling'])>6: reasons.append('large residual curvature')
    if item['source_ink']['marked_content_with_12px_output_margin_pct']<99.9: reasons.append('writing/crop margin risk')
    if item['source_ink'].get('edge_ink_with_12px_output_margin_pct',100)<99.9: reasons.append('edge mark risk')
    if item['fixture']=='occluded': reasons.append('known occlusion; do not imply recovered writing')
    item['synthetic_preview_gate']={'pass':not reasons,'refusal_reasons':reasons}
printsummary(result)
(results/'geometry-and-ocr.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n')
