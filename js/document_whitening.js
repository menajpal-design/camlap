/**
 * Local paper normalization for photographed documents.
 * Mirrors Android DocumentWhitening.java's edge-aware percentile model.
 * Sampling uses at most a 34×34 tile map and avoids allocating a second image;
 * all output pixels, the input dimensions and source alpha are retained.
 */
const CamLabDocumentWhitening = (() => {
    const clamp = (value, low, high) => Math.max(low, Math.min(high, value));
    const luma = (r, g, b) => (77*r + 150*g + 29*b + 128) >> 8;
    const mix = (a, b, weight) => (a*(256-weight) + b*weight + 128) >> 8;

    function percentile(histogram, count) {
        let target = Math.ceil(count * 0.82);
        if (!target) return 255;
        for (let brightness = 0; brightness < histogram.length; brightness++) {
            target -= histogram[brightness];
            if (target <= 0) return brightness;
        }
        return 255;
    }

    function estimate(data, width, height) {
        const edge = Math.max(width, height);
        const tile = Math.max(8, edge / 34);
        const cols = Math.max(1, Math.round(width / tile)), rows = Math.max(1, Math.round(height / tile));
        const ranges = new Uint8Array(cols * rows), smoothed = new Uint8Array(cols * rows);
        const histogram = new Uint32Array(256), global = new Uint32Array(256);
        // Read directly from the existing original-resolution canvas buffer.
        const step = Math.max(1, Math.floor(edge / 680));
        let samples = 0;
        for (let gy = 0; gy < rows; gy++) {
            for (let gx = 0; gx < cols; gx++) {
                histogram.fill(0);
                const x0 = Math.floor(gx*width/cols), x1 = Math.floor((gx+1)*width/cols);
                const y0 = Math.floor(gy*height/rows), y1 = Math.floor((gy+1)*height/rows);
                let count = 0;
                for (let y = y0; y < y1; y += step) {
                    for (let x = x0, i = (y*width+x0)*4; x < x1; x += step, i += 4*step) {
                        if (!data[i+3]) continue;
                        const value = luma(data[i], data[i+1], data[i+2]);
                        histogram[value]++;
                        global[value]++;
                        count++;
                    }
                }
                ranges[gy*cols+gx] = percentile(histogram, count);
                samples += count;
            }
        }
        const pageLevel = percentile(global, samples);
        const floor = Math.max(70, Math.floor(pageLevel*41/100));
        for (let y = 0; y < rows; y++) {
            for (let x = 0; x < cols; x++) {
                const center = ranges[y*cols+x];
                if (center < floor) {
                    // A large dark illustration is not the paper white point.
                    smoothed[y*cols+x] = Math.max(floor, Math.min(pageLevel, center + 70));
                    continue;
                }
                let total = center*4, weight = 4;
                const tolerance = Math.max(13, Math.floor(center/11));
                for (let ny = Math.max(0,y-1); ny <= Math.min(rows-1,y+1); ny++) {
                    for (let nx = Math.max(0,x-1); nx <= Math.min(cols-1,x+1); nx++) {
                        if (nx === x && ny === y) continue;
                        const nearby = ranges[ny*cols+nx];
                        if (Math.abs(nearby-center) <= tolerance) { total += nearby; weight++; }
                    }
                }
                smoothed[y*cols+x] = Math.floor(total/weight);
            }
        }
        return { cols, rows, paper: smoothed };
    }

    function apply(image, { soft = false, brightness = 0, contrastFactor = 1 } = {}) {
        const { width, height, data } = image;
        if (!width || !height || data.length !== width * height * 4) return image;
        const { cols, rows, paper } = estimate(data, width, height);
        // Weight/column lookups are reused across rows: O(width), not O(pixels).
        const xs = new Uint8Array(width), xWeights = new Uint8Array(width);
        for (let x = 0; x < width; x++) {
            const position = clamp((x+0.5)*cols/width - 0.5, 0, cols-1);
            const left = Math.floor(position);
            xs[x] = left;
            xWeights[x] = Math.floor((position-left)*256);
        }
        const manual = brightness !== 0 || contrastFactor !== 1;
        for (let y = 0, i = 0; y < height; y++) {
            const v = clamp((y+0.5)*rows/height - 0.5, 0, rows-1);
            const iy = Math.floor(v), bottom = Math.min(rows-1, iy+1);
            const wy = Math.floor((v-iy)*256);
            for (let x = 0; x < width; x++, i+=4) {
                if (!data[i+3]) continue; // Preserve even hidden RGB in transparent pixels.
                const ix = xs[x], right = Math.min(cols-1, ix+1), wx = xWeights[x];
                const topEstimate = mix(paper[iy*cols+ix], paper[iy*cols+right], wx);
                const bottomEstimate = mix(paper[bottom*cols+ix], paper[bottom*cols+right], wx);
                let localPaper = mix(topEstimate, bottomEstimate, wy);

                const r = data[i], g = data[i+1], b = data[i+2];
                const original = luma(r,g,b);
                const max = Math.max(r,g,b), saturation = max - Math.min(r,g,b);
                if (localPaper-original >= 35 && original >= 70 && saturation < 25) {
                    // Mixed tiles can follow the bright side of a hard shadow.
                    // Match only a narrow band of nearby shaded paper; darker
                    // pencil/printed strokes must not match that band.
                    let best = 9, match = localPaper;
                    for (let gy = Math.max(0,iy-1); gy <= Math.min(rows-1,bottom+1); gy++) {
                        for (let gx = Math.max(0,ix-1); gx <= Math.min(cols-1,right+1); gx++) {
                            const candidate = paper[gy*cols+gx], distance = Math.abs(original-candidate);
                            if (distance < best && localPaper-candidate >= 28) {
                                best = distance;
                                match = candidate;
                            }
                        }
                    }
                    localPaper = match;
                }
                const whitePoint = Math.max(65,
                    localPaper - Math.max(6, Math.floor(localPaper/(soft ? 34 : 19))));
                let tone = Math.min(255, Math.floor((original*255 + Math.floor(whitePoint/2))/whitePoint));
                if (!soft) tone -= Math.floor(tone*(255-tone)/890);
                const keep = clamp((saturation-(18+Math.floor(original/14)))*12, 0, 256);
                const lift = Math.trunc((tone-original)*(max > 219 ? 23 : 43)/100);
                let red = mix(tone, clamp(r+lift,0,255), keep);
                let green = mix(tone, clamp(g+lift,0,255), keep);
                let blue = mix(tone, clamp(b+lift,0,255), keep);
                if (manual) {
                    red = contrastFactor*(red-128)+128+brightness;
                    green = contrastFactor*(green-128)+128+brightness;
                    blue = contrastFactor*(blue-128)+128+brightness;
                }
                data[i]=red; data[i+1]=green; data[i+2]=blue;
            }
        }
        return image;
    }
    return { apply };
})();
