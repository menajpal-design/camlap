package com.camlab.studio;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.util.zip.CRC32;

/** Lossless density metadata on new PNG/JPEG encoder bytes, not image resampling. */
final class PassportImageFile {
    static final int MAX_EDGE = 4096, MAX_PIXELS = 4_000_000, MAX_KIB = 8192;
    static final int MAX_BYTES = MAX_KIB * 1024;
    private static final byte[] PNG = {(byte)137,80,78,71,13,10,26,10};
    private static final byte[] PHYS = {'p','H','Y','s'};
    private static final byte[] JFIF = {'J','F','I','F',0};
    private static final int[] JPEG_QUALITIES = {95,85,75,60,45,30,15};

    private PassportImageFile() {}

    enum Format {
        PNG("PNG","png","image/png"), JPEG("JPEG","jpg","image/jpeg");
        final String label, extension, mime;
        Format(String label, String extension, String mime) {
            this.label = label; this.extension = extension; this.mime = mime;
        }
    }

    static final class Result {
        final Format format;
        final int width, height, dpi;
        final byte[] bytes;
        Result(Format f, int w, int h, int d, byte[] b) {
            format=f; width=w; height=h; dpi=d; bytes=b;
        }
    }

    static int[] dimensions(double mmW, double mmH, int dpi) {
        if (dpi < 72 || dpi > 600 || !Double.isFinite(mmW) || !Double.isFinite(mmH)
                || mmW < 12 || mmH < 12 || mmW > 250 || mmH > 250)
            throw new IllegalArgumentException("Unsupported size or DPI");
        int width=(int)Math.round(mmW*dpi/25.4), height=(int)Math.round(mmH*dpi/25.4);
        if (!validPixels(width,height)) throw new IllegalArgumentException("Pixel budget exceeded");
        return new int[]{width,height};
    }

    private static boolean validPixels(int width,int height) {
        return width>0 && height>0 && Math.max(width,height)<=MAX_EDGE && (long)width*height<=MAX_PIXELS;
    }

    static int byteLimit(int maxKiB) {
        if (maxKiB < 0 || maxKiB > MAX_KIB) throw new IllegalArgumentException("Invalid KiB cap");
        return maxKiB == 0 ? MAX_BYTES : maxKiB*1024;
    }

    static final class LimitExceeded extends IOException {
        LimitExceeded() { super("Image exceeds selected byte limit"); }
    }

    interface Encoder { boolean encode(int quality, OutputStream out) throws IOException; }

    static Result encode(Format format,int width,int height,int dpi,int maxKiB,Encoder encoder) throws IOException {
        if (!validPixels(width,height) || dpi<72 || dpi>600) throw new IOException("Unsupported pixel size or DPI");
        int limit=byteLimit(maxKiB);
        for(int quality : format==Format.PNG ? new int[]{100} : JPEG_QUALITIES) {
            if (Thread.currentThread().isInterrupted()) throw new IOException("Encoding canceled");
            // Room for at most the tiny metadata segment that may be replaced.
            BoundedStream bounded=new BoundedStream(Math.min(MAX_BYTES, limit+128));
            try {
                boolean ok=encoder.encode(quality,bounded);
                if (bounded.exceeded) continue;
                if (!ok) throw new IOException("Encoder failed");
                Result result=addDensity(format,bounded.buffer.toByteArray(),dpi,width,height);
                if(result.bytes.length<=limit) return result;
            } catch(StreamLimit ignored) {
                // Try the next explicit JPEG quality; PNG pixels and both dimensions are never reduced.
            }
        }
        throw new LimitExceeded();
    }

    private static final class StreamLimit extends RuntimeException {}
    private static final class BoundedStream extends OutputStream {
        final ByteArrayOutputStream buffer;
        final int limit;
        boolean exceeded;
        BoundedStream(int limit) { this.limit=limit; buffer=new ByteArrayOutputStream(Math.min(32768,limit)); }
        @Override public void write(int value) { check(1); buffer.write(value); }
        @Override public void write(byte[] b,int offset,int length) { check(length); buffer.write(b,offset,length); }
        private void check(int additional) {
            if (additional<0 || additional>limit-buffer.size()) { exceeded=true; throw new StreamLimit(); }
        }
    }

    static Result addDensity(Format format, byte[] encoded, int dpi,int width,int height) throws IOException {
        if (encoded.length>MAX_BYTES || dpi<72 || dpi>600 || !validPixels(width,height))
            throw new IOException("Unsupported image");
        return format == Format.PNG ? png(encoded,dpi,width,height) : jpeg(encoded,dpi,width,height);
    }

    private static Result png(byte[] src,int dpi,int width,int height) throws IOException {
        if(!starts(src,0,PNG)) throw new IOException("Invalid PNG signature");
        ByteArrayOutputStream out=new ByteArrayOutputStream(src.length+21);
        out.write(PNG);
        boolean data=false, ended=false;
        for(int at=8;at+12<=src.length;) {
            int length=i32(src,at);
            if(length<0 || length>src.length-at-12) throw new IOException("Invalid PNG chunk size");
            int next=at+12+length;
            int type=i32(src,at+4);
            if(at==8) {
                if(type!=0x49484452 || length!=13 || i32(src,at+8)!=width || i32(src,at+12)!=height)
                    throw new IOException("Incorrect PNG dimensions");
                out.write(src,at,next-at);
                int ppm=(int)Math.round(dpi/0.0254);
                put32(out,9);
                byte[] values={(byte)(ppm>>>24),(byte)(ppm>>>16),(byte)(ppm>>>8),(byte)ppm,
                        (byte)(ppm>>>24),(byte)(ppm>>>16),(byte)(ppm>>>8),(byte)ppm,1};
                out.write(PHYS);
                out.write(values);
                CRC32 crc=new CRC32(); crc.update(PHYS); crc.update(values);
                put32(out,(int)crc.getValue());
            } else if (type!=0x70485973) { // replace, never duplicate pHYs
                out.write(src,at,next-at);
            }
            data |= type==0x49444154;
            if(type==0x49454e44) { ended=length==0 && next==src.length; break; }
            at=next;
        }
        if(!data || !ended) throw new IOException("Incomplete PNG");
        return new Result(Format.PNG,width,height,dpi,out.toByteArray());
    }

    private static Result jpeg(byte[] src,int dpi,int width,int height) throws IOException {
        if(src.length<4 || u16(src,0)!=0xffd8 || u16(src,src.length-2)!=0xffd9)
            throw new IOException("Invalid JPEG");
        ByteArrayOutputStream out=new ByteArrayOutputStream(src.length+18);
        out.write(new byte[]{(byte)255,(byte)216,(byte)255,(byte)224,0,16,'J','F','I','F',0,1,2,1,
                (byte)(dpi>>>8),(byte)dpi,(byte)(dpi>>>8),(byte)dpi,0,0});
        boolean size=false;
        for(int at=2;at+4<=src.length;) {
            if((src[at]&255)!=255) throw new IOException("Invalid JPEG marker");
            int code=src[at+1]&255, length=u16(src,at+2), payload=at+4;
            if(length<2 || length>src.length-at-2) throw new IOException("Invalid JPEG segment");
            int next=at+2+length;
            if(code==0xda) {
                if(!size) throw new IOException("JPEG dimensions not found");
                out.write(src,at,src.length-at);
                return new Result(Format.JPEG,width,height,dpi,out.toByteArray());
            }
            if(code==0xc0 || code==0xc1 || code==0xc2) {
                if(length<8 || u16(src,payload+1)!=height || u16(src,payload+3)!=width)
                    throw new IOException("Incorrect JPEG dimensions");
                size=true;
            }
            // A newly encoded Bitmap must have no source EXIF to conflict with this DPI.
            if(code==0xe1 && starts(src,payload,new byte[]{'E','x','i','f',0,0}))
                throw new IOException("Unexpected JPEG EXIF");
            if(code!=0xe0 || length<7 || !starts(src,payload,JFIF)) out.write(src,at,next-at);
            at=next;
        }
        throw new IOException("Incomplete JPEG");
    }

    private static boolean starts(byte[] src,int off,byte[] value) {
        if(off<0 || off>src.length-value.length) return false;
        for(int i=0;i<value.length;i++) if(src[off+i]!=value[i]) return false;
        return true;
    }
    private static int i32(byte[] b,int i) { return (b[i]&255)<<24 | (b[i+1]&255)<<16 | (b[i+2]&255)<<8 | b[i+3]&255; }
    private static int u16(byte[] b,int i) { return (b[i]&255)<<8 | b[i+1]&255; }
    private static void put32(ByteArrayOutputStream b,int v) { b.write(v>>>24); b.write(v>>>16); b.write(v>>>8); b.write(v); }
}
