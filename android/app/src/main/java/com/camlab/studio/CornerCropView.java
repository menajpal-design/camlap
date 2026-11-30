package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.PointF;
import android.graphics.RectF;
import android.util.AttributeSet;
import android.view.MotionEvent;
import android.view.View;

/**
 * Interactive 8-handle perspective crop overlay (4 corners + 4 edge midpoints)
 * with circular magnifier loupe while dragging.
 */
public class CornerCropView extends View {

    private Bitmap image;
    private final RectF imageRect = new RectF();
    private final PointF[] corners = new PointF[]{
            new PointF(0.08f, 0.08f),
            new PointF(0.92f, 0.08f),
            new PointF(0.92f, 0.92f),
            new PointF(0.08f, 0.92f)
    };
    private PointF[] savedAutoQuad = null;

    // 0..3 = corners (TL, TR, BR, BL); 4..7 = edge midpoints (Top, Right, Bottom, Left)
    private int activeHandle = -1;
    private float lastTouchNx = 0f;
    private float lastTouchNy = 0f;

    private final Paint bmpPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Paint shadePaint = new Paint();
    private final Paint linePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint handleFillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint handleEdgeFillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint handleStrokePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint loupeBorderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint loupeCrossPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path polyPath = new Path();
    private final Path shadePath = new Path();
    private final Path loupeClipPath = new Path();

    public CornerCropView(Context context) {
        super(context);
        init();
    }

    public CornerCropView(Context context, AttributeSet attrs) {
        super(context, attrs);
        init();
    }

    private void init() {
        shadePaint.setColor(Color.argb(125, 15, 23, 42));
        shadePaint.setStyle(Paint.Style.FILL);

        linePaint.setColor(Color.parseColor("#00E6B8"));
        linePaint.setStyle(Paint.Style.STROKE);
        linePaint.setStrokeWidth(5f);

        handleFillPaint.setColor(Color.parseColor("#00A884"));
        handleFillPaint.setStyle(Paint.Style.FILL);

        handleEdgeFillPaint.setColor(Color.parseColor("#10B981"));
        handleEdgeFillPaint.setStyle(Paint.Style.FILL);

        handleStrokePaint.setColor(Color.WHITE);
        handleStrokePaint.setStyle(Paint.Style.STROKE);
        handleStrokePaint.setStrokeWidth(4f);

        loupeBorderPaint.setColor(Color.parseColor("#00A884"));
        loupeBorderPaint.setStyle(Paint.Style.STROKE);
        loupeBorderPaint.setStrokeWidth(6f);

        loupeCrossPaint.setColor(Color.parseColor("#00E6B8"));
        loupeCrossPaint.setStyle(Paint.Style.STROKE);
        loupeCrossPaint.setStrokeWidth(2.5f);
    }

    public void setImageAndCorners(Bitmap bmp, PointF[] normQuad) {
        this.image = bmp;
        if (normQuad != null && normQuad.length == 4) {
            savedAutoQuad = new PointF[4];
            for (int i = 0; i < 4; i++) {
                float cx = Math.max(0f, Math.min(1f, normQuad[i].x));
                float cy = Math.max(0f, Math.min(1f, normQuad[i].y));
                corners[i] = new PointF(cx, cy);
                savedAutoQuad[i] = new PointF(cx, cy);
            }
        } else {
            savedAutoQuad = new PointF[]{
                    new PointF(0.06f, 0.06f),
                    new PointF(0.94f, 0.06f),
                    new PointF(0.94f, 0.94f),
                    new PointF(0.06f, 0.94f)
            };
            for (int i = 0; i < 4; i++) {
                corners[i] = new PointF(savedAutoQuad[i].x, savedAutoQuad[i].y);
            }
        }
        invalidate();
    }

    public void setFullImage() {
        corners[0].set(0f, 0f);
        corners[1].set(1f, 0f);
        corners[2].set(1f, 1f);
        corners[3].set(0f, 1f);
        invalidate();
    }

    public void restoreAutoQuad() {
        if (savedAutoQuad != null && savedAutoQuad.length == 4) {
            for (int i = 0; i < 4; i++) {
                corners[i].set(savedAutoQuad[i].x, savedAutoQuad[i].y);
            }
            invalidate();
        }
    }

    public boolean isFullImage() {
        return corners[0].x <= 0.01f && corners[0].y <= 0.01f
                && corners[1].x >= 0.99f && corners[1].y <= 0.01f
                && corners[2].x >= 0.99f && corners[2].y >= 0.99f
                && corners[3].x <= 0.01f && corners[3].y >= 0.99f;
    }

    public PointF[] getNormalizedCorners() {
        PointF[] out = new PointF[4];
        for (int i = 0; i < 4; i++) {
            out[i] = new PointF(corners[i].x, corners[i].y);
        }
        return out;
    }

    private PointF getHandleNormalized(int idx) {
        if (idx < 4) return corners[idx];
        int a = idx - 4;
        int b = (a + 1) % 4;
        return new PointF((corners[a].x + corners[b].x) * 0.5f, (corners[a].y + corners[b].y) * 0.5f);
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int vw = getWidth(), vh = getHeight();
        if (image == null || vw <= 0 || vh <= 0) return;

        float pad = 28f;
        float availW = vw - pad * 2f;
        float availH = vh - pad * 2f;
        float sc = Math.min(availW / image.getWidth(), availH / image.getHeight());
        float dw = image.getWidth() * sc;
        float dh = image.getHeight() * sc;
        float ox = (vw - dw) * 0.5f;
        float oy = (vh - dh) * 0.5f;
        imageRect.set(ox, oy, ox + dw, oy + dh);

        canvas.drawBitmap(image, null, imageRect, bmpPaint);

        float[] sx = new float[4];
        float[] sy = new float[4];
        for (int i = 0; i < 4; i++) {
            sx[i] = ox + corners[i].x * dw;
            sy[i] = oy + corners[i].y * dh;
        }

        polyPath.reset();
        polyPath.moveTo(sx[0], sy[0]);
        polyPath.lineTo(sx[1], sy[1]);
        polyPath.lineTo(sx[2], sy[2]);
        polyPath.lineTo(sx[3], sy[3]);
        polyPath.close();

        // Darken outside of crop quad using EVEN_ODD fill
        shadePath.reset();
        shadePath.setFillType(Path.FillType.EVEN_ODD);
        shadePath.addRect(imageRect, Path.Direction.CW);
        shadePath.addPath(polyPath);
        canvas.drawPath(shadePath, shadePaint);

        // Draw quad outline
        canvas.drawPath(polyPath, linePaint);

        // Draw 4 edge midpoint handles (indices 4..7)
        for (int i = 0; i < 4; i++) {
            int next = (i + 1) % 4;
            float mx = (sx[i] + sx[next]) * 0.5f;
            float my = (sy[i] + sy[next]) * 0.5f;
            float r = (activeHandle == (4 + i)) ? 17f : 12f;
            canvas.drawCircle(mx, my, r, handleEdgeFillPaint);
            canvas.drawCircle(mx, my, r, handleStrokePaint);
        }

        // Draw 4 corner handles (indices 0..3)
        for (int i = 0; i < 4; i++) {
            float r = (activeHandle == i) ? 24f : 18f;
            canvas.drawCircle(sx[i], sy[i], r, handleFillPaint);
            canvas.drawCircle(sx[i], sy[i], r, handleStrokePaint);
        }

        // Draw circular magnifier loupe while dragging any handle
        if (activeHandle >= 0 && activeHandle < 8) {
            PointF hp = getHandleNormalized(activeHandle);
            float focusX = ox + hp.x * dw;
            float focusY = oy + hp.y * dh;
            drawMagnifierLoupe(canvas, vw, focusX, focusY, hp.x, hp.y);
        }
    }

    private void drawMagnifierLoupe(Canvas canvas, int vw, float focusScreenX, float focusScreenY, float normX, float normY) {
        float density = getResources().getDisplayMetrics().density;
        float radius = 48f * density;
        float margin = 16f * density;
        // Place loupe on opposite horizontal side from the finger so it is never obscured
        float cx = (focusScreenX < vw * 0.5f) ? (vw - margin - radius) : (margin + radius);
        float cy = margin + radius;

        canvas.save();
        loupeClipPath.reset();
        loupeClipPath.addCircle(cx, cy, radius, Path.Direction.CW);
        canvas.clipPath(loupeClipPath);

        canvas.drawColor(Color.parseColor("#0F172A"));

        float zoom = 2.2f;
        float imgX = normX * image.getWidth();
        float imgY = normY * image.getHeight();
        float srcHalfW = radius / zoom;
        float srcHalfH = radius / zoom;

        // Map source bitmap pixels around (imgX, imgY) into loupe circle
        float scaleToDisplay = Math.min((getWidth() - 56f) / image.getWidth(), (getHeight() - 56f) / image.getHeight());
        float bmpSrcHalf = srcHalfW / Math.max(0.05f, scaleToDisplay);
        RectF dstRect = new RectF(cx - radius, cy - radius, cx + radius, cy + radius);
        android.graphics.Rect srcRect = new android.graphics.Rect(
                Math.round(imgX - bmpSrcHalf),
                Math.round(imgY - bmpSrcHalf),
                Math.round(imgX + bmpSrcHalf),
                Math.round(imgY + bmpSrcHalf)
        );
        canvas.drawBitmap(image, srcRect, dstRect, bmpPaint);

        // Crosshair at center of loupe
        float cross = 14f * density;
        canvas.drawLine(cx - cross, cy, cx + cross, cy, loupeCrossPaint);
        canvas.drawLine(cx, cy - cross, cx, cy + cross, loupeCrossPaint);

        canvas.restore();

        // Outer white + teal border ring
        canvas.drawCircle(cx, cy, radius, handleStrokePaint);
        canvas.drawCircle(cx, cy, radius + 2f, loupeBorderPaint);
    }

    @Override
    public boolean onTouchEvent(MotionEvent event) {
        if (image == null || imageRect.width() <= 0 || imageRect.height() <= 0) return false;
        float x = event.getX();
        float y = event.getY();
        float nx = Math.max(0f, Math.min(1f, (x - imageRect.left) / imageRect.width()));
        float ny = Math.max(0f, Math.min(1f, (y - imageRect.top) / imageRect.height()));

        switch (event.getAction()) {
            case MotionEvent.ACTION_DOWN:
                activeHandle = -1;
                float bestDist = 96f;
                // Check all 8 handles (0..3 corners prioritized slightly over 4..7 midpoints)
                for (int i = 0; i < 8; i++) {
                    PointF hp = getHandleNormalized(i);
                    float hx = imageRect.left + hp.x * imageRect.width();
                    float hy = imageRect.top + hp.y * imageRect.height();
                    float d = (float) Math.hypot(x - hx, y - hy);
                    float threshold = (i < 4) ? bestDist : Math.min(bestDist, 76f);
                    if (d < threshold) {
                        bestDist = d;
                        activeHandle = i;
                    }
                }
                lastTouchNx = nx;
                lastTouchNy = ny;
                if (activeHandle != -1 && getParent() != null) {
                    getParent().requestDisallowInterceptTouchEvent(true);
                }
                invalidate();
                return activeHandle != -1;

            case MotionEvent.ACTION_MOVE:
                if (activeHandle >= 0 && activeHandle < 4) {
                    corners[activeHandle].set(nx, ny);
                    invalidate();
                    return true;
                } else if (activeHandle >= 4 && activeHandle < 8) {
                    float dx = nx - lastTouchNx;
                    float dy = ny - lastTouchNy;
                    int a = activeHandle - 4;
                    int b = (a + 1) % 4;
                    // Clamp delta so both endpoints stay inside [0..1]
                    float minDx = Math.max(-corners[a].x, -corners[b].x);
                    float maxDx = Math.min(1f - corners[a].x, 1f - corners[b].x);
                    float minDy = Math.max(-corners[a].y, -corners[b].y);
                    float maxDy = Math.min(1f - corners[a].y, 1f - corners[b].y);
                    float cdx = Math.max(minDx, Math.min(maxDx, dx));
                    float cdy = Math.max(minDy, Math.min(maxDy, dy));
                    corners[a].offset(cdx, cdy);
                    corners[b].offset(cdx, cdy);
                    lastTouchNx = nx;
                    lastTouchNy = ny;
                    invalidate();
                    return true;
                }
                break;

            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_CANCEL:
                activeHandle = -1;
                if (getParent() != null) {
                    getParent().requestDisallowInterceptTouchEvent(false);
                }
                invalidate();
                return true;
        }
        return super.onTouchEvent(event);
    }
}
