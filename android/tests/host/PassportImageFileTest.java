package com.camlab.studio;

import java.awt.image.BufferedImage;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;
import java.util.Random;
import java.util.concurrent.atomic.AtomicInteger;
import javax.imageio.ImageIO;
import javax.imageio.ImageWriteParam;
import javax.imageio.ImageWriter;
import javax.imageio.stream.MemoryCacheImageOutputStream;

public final class PassportImageFileTest {
    static void require(boolean ok,String label) { if(!ok) throw new AssertionError(label); }

    static PassportImageFile.Encoder encoder(BufferedImage image, boolean png) {
        return (q,out) -> {
            ByteArrayOutputStream encoded = new ByteArrayOutputStream();
            if(png) {
                if (!ImageIO.write(image,"png",encoded)) return false;
                encoded.writeTo(out);
                return true;
            }
            ImageWriter writer=ImageIO.getImageWritersByFormatName("jpeg").next();
            try(MemoryCacheImageOutputStream stream=new MemoryCacheImageOutputStream(encoded)) {
                writer.setOutput(stream);
                ImageWriteParam params=writer.getDefaultWriteParam();
                params.setCompressionMode(ImageWriteParam.MODE_EXPLICIT);
                params.setCompressionQuality(q/100f);
                writer.write(null,new javax.imageio.IIOImage(image,null,null),params);
            } finally { writer.dispose(); }
            encoded.writeTo(out);
            return true;
        };
    }

    public static void main(String[] args) throws Exception {
        Path out=Paths.get(args[0]);
        int[] size=PassportImageFile.dimensions(37.592,50.292,300);
        require(Arrays.equals(size,new int[]{444,594}),"physical size");
        require(Arrays.equals(PassportImageFile.dimensions(50.292,37.592,600),new int[]{1188,888}),
                "landscape 600dpi");
        require(PassportImageFile.byteLimit(100)==102400,"exact KiB");
        for (int bad : new int[]{71,601}) {
            try {PassportImageFile.dimensions(30,40,bad);throw new AssertionError("DPI allowed");}
            catch(IllegalArgumentException expected) {}
        }
        try {PassportImageFile.dimensions(250,250,600);throw new AssertionError("oversized render allowed");}
        catch(IllegalArgumentException expected) {}
        BufferedImage texture=new BufferedImage(size[0],size[1],BufferedImage.TYPE_INT_RGB);
        Random random=new Random(71);
        for(int y=0;y<size[1];y++)for(int x=0;x<size[0];x++) texture.setRGB(x,y,random.nextInt());
        PassportImageFile.Result png=PassportImageFile.encode(PassportImageFile.Format.PNG,size[0],size[1],300,0,encoder(texture,true));
        BufferedImage decoded=ImageIO.read(new ByteArrayInputStream(png.bytes));
        require(decoded.getRGB(160,80)==texture.getRGB(160,80),"PNG changed source pixels");
        PassportImageFile.Result jpeg=PassportImageFile.encode(PassportImageFile.Format.JPEG,size[0],size[1],300,100,encoder(texture,false));
        require(jpeg.bytes.length<=102400,"100 KiB cap");
        require(jpeg.bytes.length<PassportImageFile.encode(PassportImageFile.Format.JPEG,size[0],size[1],300,0,
                encoder(texture,false)).bytes.length,"quality fallback did not run");
        Files.write(out.resolve("photo.png"),png.bytes);
        Files.write(out.resolve("photo.jpg"),jpeg.bytes);
        Files.write(out.resolve("density72.jpg"), PassportImageFile.addDensity(
                PassportImageFile.Format.JPEG,jpeg.bytes,72,size[0],size[1]).bytes);
        Files.write(out.resolve("density600.png"), PassportImageFile.addDensity(
                PassportImageFile.Format.PNG,png.bytes,600,size[0],size[1]).bytes);
        try {PassportImageFile.addDensity(PassportImageFile.Format.PNG,png.bytes,300,100,200);
            throw new AssertionError("misstated pixel dimensions");}
        catch(IOException expected) {}
        try {PassportImageFile.encode(PassportImageFile.Format.PNG,size[0],size[1],300,1,encoder(texture,true));
            throw new AssertionError("impossible PNG accepted");}
        catch(PassportImageFile.LimitExceeded expected) {}
        AtomicInteger attempts=new AtomicInteger();
        try {PassportImageFile.encode(PassportImageFile.Format.JPEG,size[0],size[1],300,1,(q,stream)->{
                attempts.incrementAndGet(); stream.write(new byte[2048]); return true;});
            throw new AssertionError("impossible JPEG accepted");}
        catch(PassportImageFile.LimitExceeded expected) {require(attempts.get()==7,"unbounded retries");}
        System.out.println("Passport image tests passed: limits, unchanged PNG pixels, JPEG quality retries, density replacement");
    }
}
