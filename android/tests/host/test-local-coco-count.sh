#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
src="$android/app/src/main/java/com/camlab/studio"
cat > "$work/PolicyTest.java" <<'JAVA'
package com.camlab.studio;
import java.io.*;
public class PolicyTest {
    public static void main(String[] args) throws Exception {
        CocoCountPolicy.validateInput(640,480,640*480*3,17,.5f);
        for (int w : new int[]{0,641,Integer.MAX_VALUE}) {
            try { CocoCountPolicy.validateInput(w,480,0,17,.5f); throw new AssertionError(); }
            catch (IllegalArgumentException expected) {}
        }
        if (CocoCountPolicy.compositeWhite(0,0)!=255 || CocoCountPolicy.compositeWhite(54,255)!=54)
            throw new AssertionError("Bad alpha conversion");
        for(int bytes : new int[]{64, CocoCountPolicy.MODEL_BYTES, CocoCountPolicy.MODEL_BYTES+1}) {
            try {
                CocoCountPolicy.verify(new InputStream() {
                    int available=bytes;
                    public int read() { return available-- > 0 ? 0 : -1; }
                    public int read(byte[] b,int at,int length) {
                        int count=Math.min(available,length);
                        if(count<=0)return -1;
                        available-=count;
                        return count;
                    }
                }, false);
                throw new AssertionError("Bad model accepted");
            } catch(IOException expected) {}
        }
        if (CocoCountPolicy.hits(3, new float[]{.1f,.1f,.2f,.2f, .2f,.2f,.3f,.3f, .3f,.3f,.4f,.4f},
                new float[]{.6f,.7f,Float.NaN},new float[]{17,18,17},17,.5f).size()!=1)
            throw new AssertionError("Incorrect sparse category/score filtering");
        try { CocoCountPolicy.hits(101,new float[404],new float[101],new float[101],17,.5f);
            throw new AssertionError("Oversize model output");
        } catch(IOException expected) {}
        System.out.println("Local COCO model bounds, SHA refusal, uint8 and hit policy passed");
    }
}
JAVA
javac -d "$work" "$src/CocoCountPolicy.java" "$work/PolicyTest.java"
java -cp "$work" com.camlab.studio.PolicyTest
if [ "$#" -eq 3 ]; then
    cat > "$work/RuntimeTest.java" <<'JAVA'
package com.camlab.studio;
import java.awt.image.BufferedImage;
import java.io.*;
import java.nio.ByteBuffer;
import java.util.List;
import javax.imageio.ImageIO;
public class RuntimeTest {
    static List<CocoCountPolicy.Hit> run(File model, BufferedImage image, float score) throws Exception {
        ByteBuffer rgb = ByteBuffer.allocateDirect(image.getWidth()*image.getHeight()*3);
        for(int y=0;y<image.getHeight();y++)for(int x=0;x<image.getWidth();x++){
            int p=image.getRGB(x,y); rgb.put((byte)(p>>>16)).put((byte)(p>>>8)).put((byte)p);
        }
        rgb.flip();
        long start=System.nanoTime();
        try(InputStream in=new FileInputStream(model)) {
            List<CocoCountPolicy.Hit> hits=LocalCocoDetector.detect(in,rgb,image.getWidth(),image.getHeight(),17,score);
            System.out.println("Verified model + CPU inference: "+hits.size()+" cat(s) at "+score+" in "+(System.nanoTime()-start)/1_000_000+" ms");
            return hits;
        }
    }
    public static void main(String[] args) throws Exception {
        File model = new File(args[0]);
        BufferedImage cats=ImageIO.read(new File(args[1]));
        List<CocoCountPolicy.Hit> low=run(model,cats,.30f);
        if(run(model,cats,.50f).size()!=1 || low.size()!=2
                || low.stream().filter(hit->hit.x<.52f).count()!=1)
            throw new AssertionError("Unexpected reference localization");
        BufferedImage white=new BufferedImage(640,480,BufferedImage.TYPE_INT_RGB);
        java.awt.Graphics2D g=white.createGraphics();
        g.setColor(java.awt.Color.WHITE);g.fillRect(0,0,640,480);g.dispose();
        if(!run(model,white,.30f).isEmpty()) throw new AssertionError("Blank produced a cat");
    }
}
JAVA
    javac -cp "$1:$work" -d "$work" "$src/LocalCocoDetector.java" "$work/RuntimeTest.java"
    java -Djava.awt.headless=true -cp "$1:$work" com.camlab.studio.RuntimeTest "$2" "$3"
fi
