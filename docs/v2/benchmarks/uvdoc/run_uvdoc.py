"""Run the pinned official model locally. This script uses ONNX as data, not remote code."""
import argparse
import json
import resource
from pathlib import Path
from time import perf_counter

import numpy as np
from PIL import Image
import onnx
from onnx import helper, TensorProto
import onnxruntime as ort

parser=argparse.ArgumentParser()
parser.add_argument('--grid',action='store_true',help='instrument final grid as an extra graph output for diagnostics only')
args=parser.parse_args()
spec=onnx.load('uvdoc.onnx',load_external_data=False)
assert not any(x.data_location == TensorProto.EXTERNAL for x in spec.graph.initializer)
producer={name: node for node in spec.graph.node for name in node.output}
final=producer[spec.graph.output[0].name]
while final.op_type=='Identity':
    final=producer[final.input[0]]
assert final.op_type=='GridSample'
src_name=final.input[0]
while src_name in producer and producer[src_name].op_type=='Identity':
    src_name=producer[src_name].input[0]
assert src_name==spec.graph.input[0].name
settings={a.name:helper.get_attribute_value(a) for a in final.attribute}
assert settings=={'padding_mode':b'zeros','mode':b'bilinear','align_corners':1}
grid=final.input[1]
if args.grid:
    # Only attach an output to the exact pinned graph; no weights or computation change.
    spec.graph.output.append(helper.make_tensor_value_info(grid, TensorProto.FLOAT,[1,None,None,2]))
    load=spec.SerializeToString()
else:
    load='uvdoc.onnx'
del spec,producer,final

opts=ort.SessionOptions()
opts.intra_op_num_threads=2
opts.inter_op_num_threads=1
opts.execution_mode=ort.ExecutionMode.ORT_SEQUENTIAL
started=perf_counter()
session=ort.InferenceSession(load,sess_options=opts,providers=['CPUExecutionProvider'])
result={'runtime':ort.__version__,'threads':2,'init_ms':round((perf_counter()-started)*1000,2),'grid_output':args.grid,'fixtures':[]}
out=Path('results')
out.mkdir(exist_ok=True)
for kind in ['flat','flat_edge','smooth','crease','occluded']:
    source=np.asarray(Image.open(Path('fixtures')/(kind+'.png')).convert('RGB'))
    # PaddleX reference uses BGR and divide by 255 on the original-sized image.
    tensor=np.ascontiguousarray(source[...,::-1].transpose(2,0,1)[None].astype(np.float32)/255)
    started=perf_counter()
    prediction=session.run(None,{session.get_inputs()[0].name:tensor})
    elapsed=round((perf_counter()-started)*1000,1)
    corrected=prediction[0][0].transpose(1,2,0)[...,::-1]
    pixels=np.clip(corrected*255,0,255).astype(np.uint8)
    values={'fixture':kind,'inference_ms':elapsed,'output_shape':list(pixels.shape)}
    png=out/(kind+'-output.png')
    if args.grid:
        assert np.array_equal(pixels,np.asarray(Image.open(png)))
        field=prediction[1][0]
        H,W=source.shape[:2]
        # Independently implement ONNX normalized backward bilinear grid sampling with zero padding.
        gx=(field[...,0]+1)/2*(W-1)
        gy=(field[...,1]+1)/2*(H-1)
        x0=np.floor(gx).astype(int); y0=np.floor(gy).astype(int)
        u=gx-x0; v=gy-y0
        sample=np.zeros_like(corrected,dtype=np.float64)
        for dx,dy,weight in [(0,0,(1-u)*(1-v)),(1,0,u*(1-v)),(0,1,(1-u)*v),(1,1,u*v)]:
            x=x0+dx; y=y0+dy
            present=(x>=0)&(x<W)&(y>=0)&(y<H)
            sample[present]+=source[y[present],x[present]]*weight[present,None]/255
        error=np.max(np.abs(sample-corrected))
        assert error<1e-4,(kind,error)
        jac=(gx[:-1,1:]-gx[:-1,:-1])*(gy[1:,:-1]-gy[:-1,:-1])-(gy[:-1,1:]-gy[:-1,:-1])*(gx[1:,:-1]-gx[:-1,:-1])
        np.savez_compressed(out/(kind+'-grid.npz'),gx=gx,gy=gy)
        values.update({'nonpositive_grid_cells_pct':float(np.mean(jac<=0)*100),
            'oob_samples_pct':float(np.mean((gx<0)|(gx>W-1)|(gy<0)|(gy>H-1))*100),
            'jacobian_p01_median_p99':np.quantile(jac,[.01,.5,.99]).tolist(),
            'bilinear_reproduction_max_abs':float(error),
            'source_sample_bbox':[float(gx.min()),float(gy.min()),float(gx.max()),float(gy.max())]})
    else:
        Image.fromarray(pixels).save(png)
    result['fixtures'].append(values)
    print(json.dumps(values),flush=True)
result['process_peak_rss_mib']=round(resource.getrusage(resource.RUSAGE_SELF).ru_maxrss/1024,2)
(out/('grid-run.json' if args.grid else 'official-run.json')).write_text(json.dumps(result,indent=2)+'\n')
print(json.dumps(result,indent=2))
