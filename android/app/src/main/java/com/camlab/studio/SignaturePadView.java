package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.util.AttributeSet;
import android.view.MotionEvent;
import android.view.View;
import android.widget.Toast;

public class SignaturePadView extends View {
    private final SignatureInk ink = new SignatureInk();
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path path = new Path();
    private int pointer = -1;
    private Runnable onChanged;

    public SignaturePadView(Context context) { this(context, null); }

    public SignaturePadView(Context context, AttributeSet attrs) {
        super(context, attrs);
        paint.setColor(Color.parseColor("#0F172A"));
        paint.setStrokeWidth(3.5f * getResources().getDisplayMetrics().density);
        paint.setStrokeCap(Paint.Cap.ROUND);
        paint.setStrokeJoin(Paint.Join.ROUND);
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        drawCommitted(canvas);
        drawStroke(canvas, ink.pending());
    }

    private void drawCommitted(Canvas canvas) {
        for (int i = 0; i < ink.count(); i++) drawStroke(canvas, ink.at(i));
    }

    private void drawStroke(Canvas canvas, SignatureInk.Stroke stroke) {
        if (stroke == null || stroke.size() == 0) return;
        if (stroke.size() == 1) {
            paint.setStyle(Paint.Style.FILL);
            canvas.drawCircle(stroke.x(0), stroke.y(0), paint.getStrokeWidth() / 2f, paint);
            return;
        }
        paint.setStyle(Paint.Style.STROKE);
        path.rewind();
        path.moveTo(stroke.x(0), stroke.y(0));
        for (int i = 1; i < stroke.size(); i++) path.lineTo(stroke.x(i), stroke.y(i));
        canvas.drawPath(path, paint);
    }

    private float clamp(float value, int extent) { return Math.max(0, Math.min(extent - 1, value)); }

    @Override public boolean onTouchEvent(MotionEvent event) {
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                if (!ink.begin(clamp(event.getX(), getWidth()), clamp(event.getY(), getHeight()))) {
                    Toast.makeText(getContext(), "আরও আঁকতে একটি স্ট্রোক ফেরান বা প্যাড পরিষ্কার করুন।", Toast.LENGTH_SHORT).show();
                    return true;
                }
                pointer = event.getPointerId(0);
                if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(true);
                invalidate();
                return true;
            case MotionEvent.ACTION_MOVE:
                int index = event.findPointerIndex(pointer);
                if (index >= 0) {
                    for (int h = 0; h < event.getHistorySize(); h++)
                        ink.add(clamp(event.getHistoricalX(index, h), getWidth()), clamp(event.getHistoricalY(index, h), getHeight()));
                    ink.add(clamp(event.getX(index), getWidth()), clamp(event.getY(index), getHeight()));
                    invalidate();
                }
                return true;
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_POINTER_UP:
                int ending = event.getActionIndex();
                if (pointer == event.getPointerId(ending)) {
                    ink.add(clamp(event.getX(ending), getWidth()), clamp(event.getY(ending), getHeight()));
                    if (!ink.commit()) Toast.makeText(getContext(), "এই স্ট্রোকটি অতিরিক্ত দীর্ঘ ছিল। ছোট করে আঁকুন।",
                            Toast.LENGTH_SHORT).show();
                    finishTouch();
                    changed();
                }
                return true;
            case MotionEvent.ACTION_CANCEL:
                ink.cancel();
                finishTouch();
                changed();
                return true;
            default: return true;
        }
    }

    private void finishTouch() {
        pointer = -1;
        if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(false);
    }

    private void changed() {
        invalidate();
        if (onChanged != null) onChanged.run();
    }

    void setOnInkChanged(Runnable callback) { onChanged = callback; }
    void undo() { ink.undo(); finishTouch(); changed(); }
    void redo() { ink.redo(); finishTouch(); changed(); }
    boolean canRedo() { return ink.canRedo(); }
    public void clear() { ink.clear(); finishTouch(); changed(); }
    public boolean hasSignature() { return ink.hasInk(); }

    /** Export only committed strokes; no view background is rasterized. */
    public Bitmap exportSignatureBitmap() {
        SignatureInk.Box bounds = ink.bounds(paint.getStrokeWidth() / 2f + 2f);
        if (bounds == null) return null;
        Bitmap bitmap = Bitmap.createBitmap(bounds.width, bounds.height, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bitmap);
        canvas.translate(-bounds.left, -bounds.top);
        drawCommitted(canvas);
        return bitmap;
    }
}
