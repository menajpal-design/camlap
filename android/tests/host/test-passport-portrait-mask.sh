#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
cat > "$work/Test.java" <<'JAVA'
package com.camlab.studio;
import java.util.Arrays;
public class Test {
    static final int W=60,H=80;
    static void check(boolean good,String label) {
        if (!good) throw new AssertionError(label);
    }
    static boolean accept(float[] mask,int faceCount) {
        return PassportPortraitMask.usable(mask,W,H,faceCount,.5f,.14f,.54f,.32f);
    }
    public static void main(String[] args) {
        float[] mask = new float[W*H];
        Arrays.fill(mask,.05f);
        for (int y=12;y<H;y++) for (int x=0;x<W;x++) {
            int half=y<44?11:21;
            if (Math.abs(x-30)<half) mask[y*W+x]=.97f;
            else if (Math.abs(x-30)==half) mask[y*W+x]=.48f;
        }
        check(accept(mask,1),"clean synthetic silhouette");
        check(!accept(mask,0) && !accept(mask,2),"missing/multiple faces");
        float[] broken=mask.clone();
        broken[30*W+30]=Float.NaN;
        check(!accept(broken,1),"NaN confidence bypass");
        float[] faceHole=mask.clone();
        for (int y=20;y<41;y++) for(int x=23;x<38;x++) faceHole[y*W+x]=.1f;
        check(!accept(faceHole,1),"mask clipped face");
        float[] clothingHole=mask.clone();
        for (int y=46;y<55;y++) for(int x=20;x<40;x++) clothingHole[y*W+x]=.1f;
        check(!accept(clothingHole,1),"mask clipped chest");
        float[] flat=new float[W*H];
        Arrays.fill(flat,.5f);
        check(!accept(flat,1),"uncertain all over");
        Arrays.fill(flat,1);
        check(!accept(flat,1),"no background");
        int skin=0xffad7359, shirt=0xff1237a3;
        check(PassportPortraitMask.withMask(skin,.99f)==skin,"face color changed");
        check(PassportPortraitMask.withMask(shirt,.80f)==shirt,"shirt changed");
        check(PassportPortraitMask.withMask(0x801237a3,1)==0x801237a3,"alpha increased");
        check(PassportPortraitMask.withMask(shirt,.25f)==0,"background retained");
        int edge=PassportPortraitMask.withMask(shirt,.5f);
        check((edge&0xffffff)==(shirt&0xffffff) && (edge>>>24)>0 && (edge>>>24)<255,"edge spill or invalid alpha");
        check(!PassportPortraitMask.maskSize(Integer.MAX_VALUE,Integer.MAX_VALUE),"overflow allowed");
        check(Math.abs(PassportPortraitMask.sample(new float[]{0,1,0,1},2,2,0,.5f))<.01f,"left edge interpolation leaked");
        System.out.println("Passport mask: synthetic face and clothing, alpha-only colors, unreliable/invalid masks rejected");
    }
}
JAVA
javac -d "$work" "$android/app/src/main/java/com/camlab/studio/PassportPortraitMask.java" "$work/Test.java"
java -cp "$work" com.camlab.studio.Test
