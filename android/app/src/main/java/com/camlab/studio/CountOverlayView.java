package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.PointF;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.util.AttributeSet;
import android.view.MotionEvent;
import android.view.View;

import java.util.ArrayList;
import java.util.List;

/**
 * Interactive Object Counter Canvas:
 * Renders a loaded image and numbered emerald-green pins (1, 2, 3...).
 * Tap empty spot on image to add a pin; tap an existing pin to remove it.
 */
public class CountOverlayView extends View {

    public interface OnPinCountChangedListener {
        void onPinCountChanged(int count);
    }

    private Bitmap image;
    private final RectF imageRect = new RectF();
    private final List<PointF> pins = new ArrayList<>();
    private OnPinCountChangedListener listener;

    private final Paint bmpPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Paint pinFillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pinBorderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pinTextPaint = new Paint(Paint.ANTI_ALIAS_FLAG);

    public CountOverlayView(Context context) {
        super(context);
        init();
    }

    public CountOverlayView(Context context, AttributeSet attrs) {
        super(context, attrs);
        init();
    }

    private void init() {
        pinFillPaint.setColor(Color.parseColor("#00A884"));
        pinFillPaint.setStyle(Paint.Style.FILL);

        pinBorderPaint.setColor(Color.WHITE);
        pinBorderPaint.setStyle(Paint.Style.STROKE);
        pinBorderPaint.setStrokeWidth(4f);

        pinTextPaint.setColor(Color.WHITE);
        pinTextPaint.setTextAlign(Paint.Align.CENTER);
        pinTextPaint.setTypeface(Typeface.create(Typeface.DEFAULT, Typeface.BOLD));
    }

    public void setOnPinCountChangedListener(OnPinCountChangedListener l) {
        this.listener = l;
    }

    public void setImage(Bitmap bmp) {
        this.image = bmp;
        pins.clear();
        notifyListener();
        invalidate();
    }

    public Bitmap getImage() {
        return image;
    }

    public void setPins(List<PointF> newPins) {
        pins.clear();
        if (newPins != null) {
            for (PointF p : newPins) {
                if (p != null) {
                    pins.add(new PointF(
                            Math.max(0.01f, Math.min(0.99f, p.x)),
                            Math.max(0.01f, Math.min(0.99f, p.y))
                    ));
                }
            }
        }
        notifyListener();
        invalidate();
    }

    public boolean undoLastPin() {
        if (pins.isEmpty()) return false;
        pins.remove(pins.size() - 1);
        notifyListener();
        invalidate();
        return true;
    }

    public void clearPins() {
        pins.clear();
        notifyListener();
        invalidate();
    }

    public int getPinCount() {
        return pins.size();
    }

    private void notifyListener() {
        if (listener != null) listener.onPinCountChanged(pins.size());
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int vw = getWidth();
        int vh = getHeight();
        if (image == null || vw <= 0 || vh <= 0) return;

        float pad = 10f;
        float availW = Math.max(1f, vw - pad * 2f);
        float availH = Math.max(1f, vh - pad * 2f);
        float sc = Math.min(availW / image.getWidth(), availH / image.getHeight());
        float dw = image.getWidth() * sc;
        float dh = image.getHeight() * sc;
        float ox = (vw - dw) * 0.5f;
        float oy = (vh - dh) * 0.5f;
        imageRect.set(ox, oy, ox + dw, oy + dh);

        canvas.drawBitmap(image, null, imageRect, bmpPaint);

        float density = getResources().getDisplayMetrics().density;
        float radius = Math.max(13f * density, Math.min(18f * density, Math.min(dw, dh) * 0.042f));
        drawPinsOnCanvas(canvas, imageRect, radius);
    }

    private void drawPinsOnCanvas(Canvas canvas, RectF rect, float radius) {
        pinBorderPaint.setStrokeWidth(Math.max(2.5f, radius * 0.16f));
        pinTextPaint.setTextSize(radius * 0.92f);
        Paint.FontMetrics fm = pinTextPaint.getFontMetrics();
        float textCenterOffset = -(fm.ascent + fm.descent) * 0.5f;

        for (int i = 0; i < pins.size(); i++) {
            PointF p = pins.get(i);
            float cx = rect.left + p.x * rect.width();
            float cy = rect.top + p.y * rect.height();
            canvas.drawCircle(cx, cy, radius, pinFillPaint);
            canvas.drawCircle(cx, cy, radius, pinBorderPaint);
            canvas.drawText(String.valueOf(i + 1), cx, cy + textCenterOffset, pinTextPaint);
        }
    }

    @Override
    public boolean onTouchEvent(MotionEvent event) {
        if (image == null || imageRect.width() <= 0 || imageRect.height() <= 0) return false;
        if (event.getAction() == MotionEvent.ACTION_UP) {
            float x = event.getX();
            float y = event.getY();
            if (!imageRect.contains(x, y)) return true;

            float density = getResources().getDisplayMetrics().density;
            float hitRadius = 24f * density;
            int hitIdx = -1;
            float bestDist = hitRadius;
            for (int i = pins.size() - 1; i >= 0; i--) {
                PointF p = pins.get(i);
                float px = imageRect.left + p.x * imageRect.width();
                float py = imageRect.top + p.y * imageRect.height();
                float d = (float) Math.hypot(x - px, y - py);
                if (d < bestDist) {
                    bestDist = d;
                    hitIdx = i;
                }
            }

            if (hitIdx >= 0) {
                pins.remove(hitIdx);
            } else {
                float nx = Math.max(0.01f, Math.min(0.99f, (x - imageRect.left) / imageRect.width()));
                float ny = Math.max(0.01f, Math.min(0.99f, (y - imageRect.top) / imageRect.height()));
                pins.add(new PointF(nx, ny));
            }
            notifyListener();
            invalidate();
            return true;
        }
        return event.getAction() == MotionEvent.ACTION_DOWN || super.onTouchEvent(event);
    }

    public Bitmap exportAnnotatedBitmap() {
        if (image == null) return null;
        Bitmap out = image.copy(Bitmap.Config.ARGB_8888, true);
        Canvas c = new Canvas(out);
        int w = out.getWidth();
        int h = out.getHeight();
        float radius = Math.max(18f, Math.min(w, h) * 0.028f);
        drawPinsOnCanvas(c, new RectF(0f, 0f, w, h), radius);

        // Stamp summary badge at top-left
        Paint pillBg = new Paint(Paint.ANTI_ALIAS_FLAG);
        pillBg.setColor(Color.argb(215, 15, 23, 42));
        Paint pillText = new Paint(Paint.ANTI_ALIAS_FLAG);
        pillText.setColor(Color.WHITE);
        pillText.setTypeface(Typeface.create(Typeface.DEFAULT, Typeface.BOLD));
        float ts = Math.max(22f, Math.min(w, h) * 0.032f);
        pillText.setTextSize(ts);
        String badge = "camlab Count: " + pins.size();
        float bw = pillText.measureText(badge);
        float margin = Math.max(16f, ts * 0.7f);
        RectF pill = new RectF(margin, margin, margin + bw + ts * 1.1f, margin + ts * 1.8f);
        c.drawRoundRect(pill, ts * 0.5f, ts * 0.5f, pillBg);
        Paint.FontMetrics fm = pillText.getFontMetrics();
        float by = pill.centerY() - (fm.ascent + fm.descent) * 0.5f;
        c.drawText(badge, pill.left + ts * 0.55f, by, pillText);
        return out;
    }
}
