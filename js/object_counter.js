/* Local Count studio: manual pins, nonsemantic contrast estimates, and verified semantic boxes. */
'use strict';
(() => {
    const id = name => document.getElementById(name);
    const modal = id('cs-count-modal'), canvas = id('count-canvas'), ctx = canvas.getContext('2d');
    const modelInput = id('count-model-file'), imageInput = id('count-upload-input');
    const modelStatus = id('count-model-status'), imageStatus = id('count-source-status');
    const category = id('count-model-category'), threshold = id('count-model-score');
    const runButton = id('btn-count-model-run'), cancelButton = id('btn-count-model-cancel');
    const LENGTH = 29461455, PHOTO_BYTES = 12 * 1024 * 1024;
    let image = null, model = null, pins = [], estimates = null, semantic = null, active = null, generation = 0;

    const visible = () => modal.style.display === 'flex';
    const dimensions = img => [img.naturalWidth || img.width, img.naturalHeight || img.height];
    const bounded = (w,h) => w > 0 && h > 0 && Math.max(w,h) <= 8192 && w*h <= 16_000_000;
    const placement = () => {
        if (!image) return null;
        const [w,h] = dimensions(image), scale = Math.min(canvas.width/w,canvas.height/h);
        return {x:(canvas.width-w*scale)/2,y:(canvas.height-h*scale)/2,w:w*scale,h:h*scale};
    };

    function render() {
        ctx.fillStyle = '#0F172A';
        ctx.fillRect(0,0,canvas.width,canvas.height);
        const p = placement();
        if (p) {
            ctx.drawImage(image,p.x,p.y,p.w,p.h);
            ctx.strokeStyle = '#38BDF8';
            ctx.lineWidth = 2.5;
            for (const b of semantic?.hits || []) ctx.strokeRect(p.x+b.x1*p.w,p.y+b.y1*p.h,(b.x2-b.x1)*p.w,(b.y2-b.y1)*p.h);
            for (const marker of estimates || []) {
                ctx.beginPath();
                ctx.arc(p.x+marker.x*p.w,p.y+marker.y*p.h,5,0,Math.PI*2);
                ctx.fillStyle = '#FACC15';
                ctx.fill();
            }
            pins.forEach((pin,i) => {
                ctx.beginPath();
                const x=p.x+pin.x*p.w,y=p.y+pin.y*p.h;
                ctx.arc(x,y,12,0,Math.PI*2);
                ctx.fillStyle='#007d68';
                ctx.fill();
                ctx.lineWidth=2;
                ctx.strokeStyle='#fff';
                ctx.stroke();
                ctx.fillStyle='#fff';
                ctx.font='bold 12px sans-serif';
                ctx.textAlign='center';
                ctx.textBaseline='middle';
                ctx.fillText(String(i+1),x,y);
            });
        }
        id('count-total-badge').textContent = `হাতে দেওয়া পিন: ${pins.length}`;
        const estimate = id('count-estimate-badge');
        estimate.hidden = estimates === null;
        estimate.textContent = estimates === null ? '' : `কনট্রাস্ট দাগ (আনুমানিক): ${estimates.length}`;
    }

    function busy(value) {
        runButton.disabled = value;
        cancelButton.disabled = !value;
    }
    function stop() {
        if (active) {
            clearTimeout(active.timer);
            active.worker.terminate();
            active = null;
        }
        busy(false);
    }
    function clearForNewSource() {
        stop();
        pins = [];
        estimates = semantic = null;
        modelStatus.textContent = '';
        image?.close?.();
        image = null;
        render();
    }
    function close() {
        if (!visible()) return;
        generation++;
        modal.style.display = 'none';
        clearForNewSource();
        model = null;
        modelInput.value = imageInput.value = '';
    }
    function showSource(next, token) {
        if (!visible() || generation !== token) { next.close?.(); return; }
        if (!bounded(...dimensions(next))) {
            next.close?.();
            imageStatus.textContent = 'ছবির সর্বোচ্চ মাপ ১৬ মেগাপিক্সেল এবং প্রতি দিকে ৮১৯২ পিক্সেল।';
            return;
        }
        clearForNewSource();
        image = next;
        imageStatus.textContent = '';
        render();
    }
    function open(doc) {
        close();
        modal.style.display = 'flex';
        clearForNewSource();
        const token = ++generation;
        const source = doc?.pages?.[0];
        imageStatus.textContent = 'ছবি দিন; পিন দিতে মডেল লাগে না।';
        if (doc?.locked) {
            imageStatus.textContent = 'লক করা ডকুমেন্ট থেকে ছবি খোলা হয়নি। আগে আনলক করুন বা আলাদা ছবি দিন।';
            return;
        }
        if (typeof source === 'string' && /^data:image\/(?:png|jpeg|webp|gif|bmp|avif);base64,/i.test(source)) {
            const local = new Image();
            local.onload = () => showSource(local,token);
            local.onerror = () => { if (generation===token && visible()) imageStatus.textContent='এই পেজের ছবি খোলা যায়নি।'; };
            local.src=source;
        }
    }

    // Verify encoded dimensions before decoding a user-picked PNG/JPEG.
    async function readDimensions(file) {
        const d = new DataView(await file.slice(0,131072).arrayBuffer());
        if (d.byteLength >= 24 && [137,80,78,71,13,10,26,10].every((n,i)=>d.getUint8(i)===n) &&
            d.getUint32(8)===13 && d.getUint32(12)===0x49484452) return [d.getUint32(16),d.getUint32(20)];
        if (d.byteLength < 4 || d.getUint16(0)!==0xffd8) return null;
        let at=2;
        while (at+4<d.byteLength && d.getUint8(at)===255) {
            while (at<d.byteLength && d.getUint8(at)===255) at++;
            if (at+3>=d.byteLength) break;
            const marker=d.getUint8(at++), bytes=d.getUint16(at);
            if (bytes<2 || at+bytes>d.byteLength || marker===0xda || marker===0xd9) break;
            if ([0xc0,0xc1,0xc2].includes(marker) && bytes>=8) return [d.getUint16(at+5),d.getUint16(at+3)];
            at+=bytes;
        }
        return null;
    }
    imageInput.addEventListener('change',async () => {
        const file=imageInput.files?.[0];
        imageInput.value='';
        if (!file || !visible()) return;
        if (file.size>PHOTO_BYTES) { imageStatus.textContent='১২ MiB-এর মধ্যে PNG বা JPEG ছবি দিন।'; return; }
        stop();
        const token=++generation;
        imageStatus.textContent='স্থানীয় ছবি খোলা হচ্ছে…';
        try {
            const size=await readDimensions(file);
            if (!size || !bounded(...size)) throw new Error('image');
            if (generation!==token || !visible()) return;
            const next=await createImageBitmap(file);
            showSource(next,token);
        } catch {
            if (generation===token && visible()) imageStatus.textContent='এই PNG/JPEG খোলা যায়নি বা মাপ সীমার বাইরে। আগের ছবি বদলায়নি।';
        }
    });

    function invalidate() {
        stop();
        semantic = null;
        modelStatus.textContent = '';
        render();
    }
    category.addEventListener('change',invalidate);
    threshold.addEventListener('input',invalidate);
    modelInput.addEventListener('change', () => {
        invalidate();
        model = modelInput.files?.[0] || null;
        if (model && model.size!==LENGTH) {
            model=null;
            modelInput.value='';
            modelStatus.textContent='মডেল মেলেনি। নির্দিষ্ট SSD-MobileNet V1 opset 12 ONNX দিন।';
        } else if (model) modelStatus.textContent='মডেল ফাইল বাছা হয়েছে; গণনার আগে সঠিক SHA-256 যাচাই হবে।';
    });

    function scaledImage(maxSide) {
        const [sw,sh]=dimensions(image);
        const scale=Math.min(1,maxSide/Math.max(sw,sh));
        const c=document.createElement('canvas');
        c.width=Math.max(1,Math.round(sw*scale));
        c.height=Math.max(1,Math.round(sh*scale));
        const context=c.getContext('2d',{willReadFrequently:true});
        context.fillStyle='#fff';
        context.fillRect(0,0,c.width,c.height);
        context.drawImage(image,0,0,c.width,c.height);
        const pixels=context.getImageData(0,0,c.width,c.height).data;
        return {pixels,width:c.width,height:c.height};
    }

    const errors = {
        MODEL:'মডেল মেলেনি। নির্দিষ্ট SSD-MobileNet V1 opset 12 SHA-256-এর ফাইল দিন।',
        RUNTIME:'লোকাল ONNX রানটাইম পাওয়া যায়নি। আগে Settings-এ অফলাইন প্যাক প্রস্তুত করুন।',
        INPUT:'ছবির মাপ, ক্যাটাগরি বা স্কোর সমর্থিত নয়।',
        OUTPUT:'বিশ্বাসযোগ্য মডেল আউটপুট পাওয়া যায়নি। কোনো ফল দেখানো হয়নি।',
        FAILED:'মডেল চালানো যায়নি। হাতে দেওয়া পিন অক্ষত আছে।',
        TIME:'৩০ সেকেন্ডে মডেল শেষ হয়নি। কোনো ফল দেখানো হয়নি।'
    };

    runButton.addEventListener('click', () => {
        if (!visible() || active) return;
        if (!image) { modelStatus.textContent='আগে ছবি দিন।'; return; }
        if (!model) { modelStatus.textContent='এই ঐচ্ছিক গণনার জন্য সঠিক লোকাল ONNX মডেল দিন।'; return; }
        const cutoff=threshold.valueAsNumber;
        if (!Number.isInteger(cutoff) || cutoff<30 || cutoff>90) {
            modelStatus.textContent='স্কোর সীমা ৩০ থেকে ৯০ দিন।'; return;
        }
        if (!window.isSecureContext || !crypto.subtle || !navigator.serviceWorker?.controller || !window.Worker) {
            modelStatus.textContent=errors.RUNTIME; return;
        }
        invalidate();
        const value=Number(category.value), label=category.selectedOptions[0].textContent;
        try {
            const {pixels,width,height}=scaledImage(640);
            const rgb=new Uint8Array(width*height*3);
            for(let i=0,j=0;i<pixels.length;i+=4,j+=3){
                rgb[j]=pixels[i];rgb[j+1]=pixels[i+1];rgb[j+2]=pixels[i+2];
            }
            const worker=new Worker(new URL('js/object_count_worker.js',document.baseURI));
            const job={worker,timer:0};
            const finish = ({error,hits}) => {
                if (active!==job || !visible()) return;
                stop();
                if (error || !Array.isArray(hits)) { modelStatus.textContent=errors[error]||errors.FAILED; return; }
                semantic={label, hits, cutoff};
                modelStatus.textContent=`লোকাল মডেল: ${label} ${hits.length}টি · স্কোর সীমা ${cutoff}% · হাতে যাচাই করুন।`;
                render();
            };
            active=job;
            job.timer=setTimeout(()=>finish({error:'TIME'}),30000);
            worker.onmessage=e=>finish(e.data);
            worker.onerror=()=>finish({error:'FAILED'});
            busy(true);
            modelStatus.textContent='মডেলের SHA-256 যাচাই ও অফলাইন গণনা চলছে…';
            try { worker.postMessage({file:model,category:value,threshold:cutoff/100,width,height,rgb},[rgb.buffer]); }
            catch { finish({error:'FAILED'}); }
        } catch { modelStatus.textContent=errors.FAILED; }
    });

    cancelButton.addEventListener('click',()=>{
        stop();
        modelStatus.textContent='মডেল থামানো হয়েছে। হাতে দেওয়া পিন অক্ষত।';
    });
    canvas.addEventListener('click',event=>{
        const p=placement();
        if (!p) return;
        const rect=canvas.getBoundingClientRect();
        const point={x:((event.clientX-rect.left)*canvas.width/rect.width-p.x)/p.w,
            y:((event.clientY-rect.top)*canvas.height/rect.height-p.y)/p.h};
        if (point.x<0 || point.x>1 || point.y<0 || point.y>1) return;
        const hit=pins.findIndex(pin=>Math.hypot((pin.x-point.x)*p.w,(pin.y-point.y)*p.h)<=15);
        if(hit>=0) pins.splice(hit,1);
        else if (pins.length<500) pins.push(point);
        render();
    });
    id('btn-count-undo').addEventListener('click',()=>{pins.pop();render();});
    id('btn-count-clear').addEventListener('click',()=>{pins=[];render();});
    id('btn-close-count-modal').addEventListener('click',close);
    modal.addEventListener('click',e=>{if(e.target===modal)close();});

    id('btn-count-auto').addEventListener('click',()=>{
        if(!image){imageStatus.textContent='আগে ছবি দিন।';return;}
        const {width:w,height:h,pixels}=scaledImage(140);
        const n=w*h, seen=new Uint8Array(n);
        const contrast=i=>Math.abs(pixels[i*4]-pixels[0])+Math.abs(pixels[i*4+1]-pixels[1])+Math.abs(pixels[i*4+2]-pixels[2])>65;
        estimates=[];
        for(let i=0;i<n;i++){
            if(seen[i]||!contrast(i))continue;
            const queue=[i];seen[i]=1;
            let count=0,sx=0,sy=0;
            for(let k=0;k<queue.length;k++){
                const p=queue[k],x=p%w,y=Math.floor(p/w);
                count++;sx+=x;sy+=y;
                const next=[x>0?p-1:-1,x+1<w?p+1:-1,y>0?p-w:-1,y+1<h?p+w:-1];
                for(const j of next)if(j>=0&&!seen[j]&&contrast(j)){seen[j]=1;queue.push(j);}
            }
            if(count>=14&&count<=n*.28)estimates.push({x:sx/count/w,y:sy/count/h});
        }
        render();
    });
    id('btn-count-save-img').addEventListener('click',()=>{
        if(!image){imageStatus.textContent='আগে ছবি দিন।';return;}
        const out=document.createElement('canvas');out.width=canvas.width;out.height=canvas.height;
        const c=out.getContext('2d');c.drawImage(canvas,0,0);
        const label=`পিন: ${pins.length}${semantic ? ' | মডেল: '+semantic.label+' '+semantic.hits.length : ''}${estimates ? ' | আনুমানিক দাগ: '+estimates.length : ''}`;
        c.font='bold 14px sans-serif';c.fillStyle='rgba(15,23,42,.85)';
        c.fillRect(7,7,Math.min(out.width-14,c.measureText(label).width+14),26);
        c.fillStyle='#fff';c.fillText(label,14,25,out.width-28);
        const link=document.createElement('a');link.href=out.toDataURL('image/png');link.download='CamLab_Count_Preview.png';link.click();
    });
    globalThis.CamLabObjectCounter=Object.freeze({open,close});
})();
