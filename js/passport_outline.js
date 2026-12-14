/* Explicit passport outline. No model, no guessed semantic boundary or photo storage. */
'use strict';
const PassportOutline = (() => {
    const MAX_POINTS = 64, MAX_PIXELS = 4_000_000, GUARD = 3;
    const bounded = (w,h) => w>=80 && h>=80 && Math.max(w,h)<=4096 && w*h<=MAX_PIXELS;
    const orient = (a,b,c) => (b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
    const on = (a,b,p) => Math.min(a.x,b.x)<=p.x && p.x<=Math.max(a.x,b.x)
        && Math.min(a.y,b.y)<=p.y && p.y<=Math.max(a.y,b.y);
    function intersects(a,b,c,d) {
        const abC=orient(a,b,c), abD=orient(a,b,d), cdA=orient(c,d,a), cdB=orient(c,d,b);
        return (abC===0 && on(a,b,c)) || (abD===0 && on(a,b,d)) || (cdA===0 && on(c,d,a)) || (cdB===0 && on(c,d,b))
            || ((abC>0)!==(abD>0) && (cdA>0)!==(cdB>0) && !!(abC && abD && cdA && cdB));
    }
    function validate(points,w,h) {
        if (!bounded(w,h)) return 'size';
        if (!Array.isArray(points) || points.length<3 || points.length>MAX_POINTS) return 'points';
        if (points.some(p=>!p||!Number.isInteger(p.x)||!Number.isInteger(p.y)||p.x<0||p.y<0||p.x>w||p.y>h)) return 'range';
        if (new Set(points.map(({x,y})=>x+','+y)).size !== points.length) return 'cross';
        let twice=0, x0=w, y0=h, x1=0, y1=0;
        for (let i=0;i<points.length;i++) {
            const a=points[i], b=points[(i+1)%points.length], before=points[(i+points.length-1)%points.length];
            if (!orient(before,a,b) && (before.x-a.x)*(b.x-a.x)+(before.y-a.y)*(b.y-a.y)>0) return 'cross';
            for(let j=i+2;j<points.length;j++) {
                if(i===0 && j===points.length-1) continue;
                if(intersects(a,b,points[j],points[(j+1)%points.length])) return 'cross';
            }
            twice+=a.x*b.y-b.x*a.y;
            x0=Math.min(x0,a.x); y0=Math.min(y0,a.y); x1=Math.max(x1,a.x); y1=Math.max(y1,a.y);
        }
        const area=Math.abs(twice)/(2*w*h);
        return area<.05 || area>.93 || x1-x0<w*.20 || y1-y0<h*.20 ? 'area' : null;
    }
    function canvas(w,h) { const c=document.createElement('canvas'); c.width=w; c.height=h; return c; }
    function path(ctx,points,sx=1,sy=1) {
        ctx.beginPath();
        if(!points.length)return;
        ctx.moveTo(points[0].x*sx,points[0].y*sy);
        for(const {x,y} of points.slice(1)) ctx.lineTo(x*sx,y*sy);
        if(points.length>2)ctx.closePath();
    }
    function cutout(source,points) {
        const w=source?.naturalWidth,h=source?.naturalHeight, error=validate(points,w,h);
        if(error)return {error};
        const c=canvas(w,h);
        const ctx=c.getContext('2d',{willReadFrequently:true});
        try {
            // Keep any pixel touched by the outline or its outward three-pixel
            // guard fully opaque. Never mix its RGB with the new background.
            path(ctx,points);
            ctx.fillStyle=ctx.strokeStyle='#fff';
            ctx.lineWidth=2*GUARD; ctx.lineJoin='round'; ctx.lineCap='round';
            ctx.fill(); ctx.stroke();
            const mask=ctx.getImageData(0,0,w,h).data;
            ctx.clearRect(0,0,w,h);
            ctx.drawImage(source,0,0);
            const data=ctx.getImageData(0,0,w,h);
            let changed=0;
            for(let i=3;i<data.data.length;i+=4) {
                if(data.data[i]!==255) return {error:'alpha'};
                if(!mask[i]) { data.data[i]=0; changed++; }
            }
            if(changed<w*h*.04)return {error:'area'};
            ctx.putImageData(data,0,0);
            return {canvas:c};
        } catch {
            return {error:'source'};
        }
    }

    function bind({snapshot,current,commit}) {
        const id = name => document.getElementById('passport-outline-'+name);
        const dlg=id('dialog'), view=id('canvas'), ctx=view.getContext('2d');
        const color=id('color'), note=id('status'), add=id('apply'), preview=id('preview'), undo=id('undo'), reset=id('clear');
        const cursor={x:0,y:0};
        let ref=null, points=[], reviewed=null, validColor=null, showKeyboardCursor=false;
        const errors={
            points:'সীমা আঁকতে আলাদা অন্তত ৩টি বিন্দু দিন।',
            cross:'সীমার রেখা একে অন্যকে ছেদ বা স্পর্শ করতে পারবে না। বিন্দু সরিয়ে আবার চেষ্টা করুন।',
            area:'সীমার ভেতরে মুখ, চুল ও পোশাকসহ যথেষ্ট জায়গা রাখুন। বাইরে পটভূমিও থাকতে হবে।',
            range:'ছবির ভেতরে বিন্দু দিন।',
            size:'৮০ × ৮০ পিক্সেল থেকে ৪ মেগাপিক্সেলের ছবি দিন। কোনো দিক ৪০৯৬ পিক্সেলের বেশি নয়।',
            alpha:'ছবিতে স্বচ্ছ অংশ আছে। এই পদ্ধতির জন্য অস্বচ্ছ ছবি দিন।',
            source:'ছবিটি বদলেছে বা পড়া যায়নি। বন্ধ করে নতুন ছবিতে আবার শুরু করুন।'
        };
        const announce = text => {note.textContent=text;};
        const discard = () => {reviewed=null;validColor=null;add.disabled=true;};
        function draw() {
            if(!ref)return;
            const img=ref.source, sx=view.width/img.naturalWidth, sy=view.height/img.naturalHeight;
            ctx.clearRect(0,0,view.width,view.height);
            if(reviewed) { ctx.fillStyle=validColor;ctx.fillRect(0,0,view.width,view.height); }
            ctx.drawImage(reviewed||img,0,0,view.width,view.height);
            if(!reviewed) {
                path(ctx,points,sx,sy);
                ctx.strokeStyle='#081326';ctx.lineWidth=6;ctx.stroke();
                ctx.strokeStyle='#fce03c';ctx.lineWidth=2;ctx.stroke();
                for(const p of points){ctx.beginPath();ctx.arc(p.x*sx,p.y*sy,4,0,Math.PI*2);ctx.fillStyle='#ffec77';ctx.fill();ctx.strokeStyle='#162134';ctx.stroke();}
                if(showKeyboardCursor) {
                    ctx.beginPath();ctx.arc(cursor.x*sx,cursor.y*sy,9,0,Math.PI*2);
                    ctx.lineWidth=4;ctx.strokeStyle='#10131f';ctx.stroke();
                    ctx.lineWidth=2;ctx.strokeStyle='#fff';ctx.stroke();
                }
            }
            undo.disabled=reset.disabled=!points.length;
            preview.disabled=points.length<3;
        }
        function movePoint(x,y) {
            if(!current(ref)) { discard();announce(errors.source);return; }
            if(points.length>=MAX_POINTS) { announce('সর্বোচ্চ ৬৪টি বিন্দু দেওয়া যায়।');return; }
            discard();
            points.push({x,y});
            announce('বিন্দু: '+points.length);
            draw();
        }
        id('open').addEventListener('click',()=>{
            ref=snapshot();points=[];showKeyboardCursor=false;discard();
            if(!ref?.source) {
                document.getElementById('passport-bg-status').textContent='প্রথমে ছবিটি আপলোড করুন।';
                return;
            }
            const w=ref.source.naturalWidth,h=ref.source.naturalHeight;
            if(!bounded(w,h)) {
                document.getElementById('passport-bg-status').textContent=errors.size;
                return;
            }
            const ratio=Math.min(480/w,520/h,1);
            view.width=Math.round(w*ratio);view.height=Math.round(h*ratio);
            cursor.x=Math.round(w/2);cursor.y=Math.round(h/2);
            color.value=ref.color;
            announce('মুখ, চুল ও পোশাকের সামান্য বাইরে বিন্দু বসান।');
            dlg.showModal();
            draw();
        });
        view.addEventListener('click',e=>{
            if(!ref||!dlg.open)return;
            const b=view.getBoundingClientRect(), img=ref.source;
            showKeyboardCursor=false;
            movePoint(Math.round((e.clientX-b.left)*img.naturalWidth/b.width),Math.round((e.clientY-b.top)*img.naturalHeight/b.height));
        });
        view.addEventListener('keydown',e=>{
            if(!ref||!dlg.open)return;
            const dir={ArrowUp:[0,-1],ArrowDown:[0,1],ArrowLeft:[-1,0],ArrowRight:[1,0]}[e.key];
            if(!dir && e.key!=='Enter' && e.key!==' ')return;
            e.preventDefault();
            showKeyboardCursor=true;
            if(dir) {
                discard();
                const img=ref.source, step=e.shiftKey?1:Math.max(1,Math.round(Math.max(img.naturalWidth,img.naturalHeight)/60));
                cursor.x=Math.max(0,Math.min(img.naturalWidth,cursor.x+dir[0]*step));
                cursor.y=Math.max(0,Math.min(img.naturalHeight,cursor.y+dir[1]*step));
                announce('কার্সর: '+cursor.x+', '+cursor.y+'। বিন্দু: '+points.length);
                draw();
            } else movePoint(cursor.x,cursor.y);
        });
        undo.addEventListener('click',()=>{discard();points.pop();announce('বিন্দু: '+points.length);draw();});
        reset.addEventListener('click',()=>{discard();points=[];announce('সব বিন্দু মুছে গেছে।');draw();});
        color.addEventListener('input',()=>{discard();announce('রং বদলেছে। আবার প্রিভিউ দেখুন।');draw();});
        preview.addEventListener('click',()=>{
            discard();
            if(!current(ref)) {announce(errors.source);return;}
            const result=cutout(ref.source,points);
            if(!result.canvas) { announce(errors[result.error]); draw(); return; }
            reviewed=result.canvas;
            validColor=color.value;
            add.disabled=false;
            announce('চুল ও পোশাকের কিনারা দেখুন। ভুল থাকলে বিন্দু ঠিক করুন। নিশ্চিত না হওয়া পর্যন্ত ডাউনলোড বা প্রিন্ট বদলাবে না।');
            draw();
        });
        add.addEventListener('click',()=>{
            if(!reviewed || !current(ref) || validColor!==color.value) { discard();announce(errors.source);return; }
            if(!commit(ref,reviewed,validColor)) { discard(); announce(errors.source);return; }
            dlg.close();
        });
        id('cancel').addEventListener('click',()=>dlg.close());
        dlg.addEventListener('close',()=>{
            discard();ref=null;points=[];view.width=1;view.height=1;
        });
    }
    return {bind, cutout, validate};
})();
