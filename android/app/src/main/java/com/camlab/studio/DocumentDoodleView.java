package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapShader;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.PointF;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.util.AttributeSet;
import android.view.MotionEvent;
import android.view.View;

import java.util.ArrayList;
import java.util.List;

/**
 * Interactive document annotation canvas supporting:
 * - Freehand Pen (black / red / blue)
 * - Semi-transparent Yellow Highlighter
 * - Mosaic / Pixelate Redaction Brush (14x14 pixel blocks via hardware BitmapShader)
 * - Draggable Custom Text Box overlays
 * with multi-step Undo, Clear, and full-resolution Bitmap export.
 */
public class DocumentDoodleView extends View {

    public static final int MODE_NONE = 0;
    public static final int MODE_PEN = 1;
    public static final int MODE_HIGHLIGHTER = 2;
    public static final int MODE_MOSAIC = 3;

    private static final class DoodleOp {
        final boolean isText;
        final int mode;
        final int color;
        final float strokeWidthFrac;
        final List<PointF> points = new ArrayList<>();
        String text;
        float textX;
        float textY;

        DoodleOp(int mode, int color, float strokeWidthFrac) {
            this.isText = false;
            this.mode = mode;
            this.color = color;
            this.strokeWidthFrac = strokeWidthFrac;
        }

        DoodleOp(String text, int color, float nx, float ny) {
            this.isText = true;
            this.mode = MODE_NONE;
            this.color = color;
            this.strokeWidthFrac = 0f;
            this.text = text;
            this.textX = nx;
            this.textY = ny;
        }
    }

    private Bitmap baseBitmap;
    private Bitmap mosaicBitmap;
    private BitmapShader mosaicShader;
    private final Matrix shaderMatrix = new Matrix();

    private final RectF imageRect = new RectF();
    private final List<DoodleOp> ops = new ArrayList<>();
    private DoodleOp activeStroke = null;
    private DoodleOp draggingText = null;

    private int drawMode = MODE_NONE;
    private int penColor = Color.parseColor("#0F172A");

    private final Paint bmpPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Paint strokePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint mosaicPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint textBgPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint textPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path tempPath = new Path();

    public DocumentDoodleView(Context context) {
        super(context);
        init();
    }

    public DocumentDoodleView(Context context, AttributeSet attrs) {
        super(context, attrs);
        init();
    }

    private void init() {
        strokePaint.setStyle(Paint.Style.STROKE);
        strokePaint.setStrokeCap(Paint.Cap.ROUND);
        strokePaint.setStrokeJoin(Paint.Join.ROUND);

        mosaicPaint.setStyle(Paint.Style.STROKE);
        mosaicPaint.setStrokeCap(Paint.Cap.ROUND);
        mosaicPaint.setStrokeJoin(Paint.Join.ROUND);

        textBgPaint.setStyle(Paint.Style.FILL);
        textBgPaint.setColor(Color.argb(215, 255, 255, 255));

        textPaint.setTypeface(Typeface.create(Typeface.DEFAULT, Typeface.BOLD));
        textPaint.setTextAlign(Paint.Align.CENTER);
    }

    public void setBaseBitmap(Bitmap bmp) {
        this.baseBitmap = bmp;
        rebuildMosaicLayer();
        invalidate();
    }

    public Bitmap getBaseBitmap() {
        return baseBitmap;
    }

    private void rebuildMosaicLayer() {
        mosaicBitmap = null;
        mosaicShader = null;
        if (baseBitmap == null || baseBitmap.getWidth() <= 0 || baseBitmap.getHeight() <= 0) return;
        try {
            int w = baseBitmap.getWidth();
            int h = baseBitmap.getHeight();
            int block = Math.max(14, Math.round(14f * (Math.max(w, h) / 900f)));
            int smallW = Math.max(6, w / block);
            int smallH = Math.max(6, h / block);
            Bitmap tiny = Bitmap.createScaledBitmap(baseBitmap, smallW, smallH, false);
            mosaicBitmap = Bitmap.createScaledBitmap(tiny, w, h, false);
            if (tiny != mosaicBitmap) tiny.recycle();
            mosaicShader = new BitmapShader(mosaicBitmap, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP);
        } catch (Exception ignored) {
            mosaicBitmap = null;
            mosaicShader = null;
        }
    }

    public void setDrawMode(int mode) {
        this.drawMode = mode;
    }

    public int getDrawMode() {
        return drawMode;
    }

    public void setPenColor(int color) {
        this.penColor = color;
    }

    public int getPenColor() {
        return penColor;
    }

    public void addTextBox(String text, int color) {
        if (text == null || text.trim().isEmpty()) return;
        int textCount = 0;
        for (DoodleOp op : ops) {
            if (op.isText) textCount++;
        }
        float ny = Math.min(0.86f, 0.30f + (textCount % 5) * 0.12f);
        ops.add(new DoodleOp(text.trim(), color, 0.5f, ny));
        invalidate();
    }

    public boolean undo() {
        if (ops.isEmpty()) return false;
        ops.remove(ops.size() - 1);
        invalidate();
        return true;
    }

    public void clearDoodles() {
        ops.clear();
        activeStroke = null;
        draggingText = null;
        invalidate();
    }

    public boolean hasDoodles() {
        return !ops.isEmpty();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int vw = getWidth();
        int vh = getHeight();
        if (baseBitmap == null || vw <= 0 || vh <= 0) return;

        float pad = 8f;
        float availW = Math.max(1f, vw - pad * 2f);
        float availH = Math.max(1f, vh - pad * 2f);
        float sc = Math.min(availW / baseBitmap.getWidth(), availH / baseBitmap.getHeight());
        float dw = baseBitmap.getWidth() * sc;
        float dh = baseBitmap.getHeight() * sc;
        float ox = (vw - dw) * 0.5f;
        float oy = (vh - dh) * 0.5f;
        imageRect.set(ox, oy, ox + dw, oy + dh);

        canvas.drawBitmap(baseBitmap, null, imageRect, bmpPaint);

        canvas.save();
        canvas.clipRect(imageRect);
        drawOpsOnCanvas(canvas, imageRect, sc);
        canvas.restore();
    }

    private void drawOpsOnCanvas(Canvas canvas, RectF targetRect, float scaleToTarget) {
        float w = targetRect.width();
        float h = targetRect.height();
        if (w <= 0f || h <= 0f) return;

        for (DoodleOp op : ops) {
            if (op.isText) {
                float tx = targetRect.left + op.textX * w;
                float ty = targetRect.top + op.textY * h;
                float textSize = Math.max(14f, Math.min(w, h) * 0.055f);
                textPaint.setTextSize(textSize);
                textPaint.setColor(op.color);

                float tw = textPaint.measureText(op.text);
                Paint.FontMetrics fm = textPaint.getFontMetrics();
                float th = fm.descent - fm.ascent;
                float padX = textSize * 0.45f;
                float padY = textSize * 0.25f;
                RectF box = new RectF(
                        tx - tw * 0.5f - padX,
                        ty - th * 0.5f - padY,
                        tx + tw * 0.5f + padX,
                        ty + th * 0.5f + padY
                );
                canvas.drawRoundRect(box, textSize * 0.22f, textSize * 0.22f, textBgPaint);
                float baseline = ty - (fm.ascent + fm.descent) * 0.5f;
                canvas.drawText(op.text, tx, baseline, textPaint);
                continue;
            }

            if (op.points.isEmpty()) continue;
            tempPath.reset();
            PointF first = op.points.get(0);
            float sx0 = targetRect.left + first.x * w;
            float sy0 = targetRect.top + first.y * h;
            tempPath.moveTo(sx0, sy0);
            if (op.points.size() == 1) {
                tempPath.lineTo(sx0 + 0.5f, sy0 + 0.5f);
            } else {
                for (int i = 1; i < op.points.size(); i++) {
                    PointF pt = op.points.get(i);
                    tempPath.lineTo(targetRect.left + pt.x * w, targetRect.top + pt.y * h);
                }
            }

            float strokePx = Math.max(3f, op.strokeWidthFrac * Math.min(w, h));
            if (op.mode == MODE_MOSAIC) {
                if (mosaicShader != null) {
                    shaderMatrix.reset();
                    shaderMatrix.postScale(scaleToTarget, scaleToTarget);
                    shaderMatrix.postTranslate(targetRect.left, targetRect.top);
                    mosaicShader.setLocalMatrix(shaderMatrix);
                    mosaicPaint.setShader(mosaicShader);
                    mosaicPaint.setStrokeWidth(strokePx);
                    canvas.drawPath(tempPath, mosaicPaint);
                } else {
                    strokePaint.setColor(Color.parseColor("#334155"));
                    strokePaint.setAlpha(245);
                    strokePaint.setStrokeWidth(strokePx);
                    canvas.drawPath(tempPath, strokePaint);
                }
            } else if (op.mode == MODE_HIGHLIGHTER) {
                strokePaint.setColor(Color.argb(115, 250, 204, 21));
                strokePaint.setStrokeWidth(strokePx);
                canvas.drawPath(tempPath, strokePaint);
            } else {
                strokePaint.setColor(op.color);
                strokePaint.setAlpha(255);
                strokePaint.setStrokeWidth(strokePx);
                canvas.drawPath(tempPath, strokePaint);
            }
        }
    }

    @Override
    public boolean onTouchEvent(MotionEvent event) {
        if (baseBitmap == null || imageRect.width() <= 0 || imageRect.height() <= 0) {
            return false;
        }
        float x = event.getX();
        float y = event.getY();
        float nx = Math.max(0f, Math.min(1f, (x - imageRect.left) / imageRect.width()));
        float ny = Math.max(0f, Math.min(1f, (y - imageRect.top) / imageRect.height()));

        if (drawMode == MODE_NONE) {
            switch (event.getAction()) {
                case MotionEvent.ACTION_DOWN:
                    draggingText = findTextOpNear(x, y);
                    if (draggingText != null) {
                        if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(true);
                        return true;
                    }
                    return false;
                case MotionEvent.ACTION_MOVE:
                    if (draggingText != null) {
                        draggingText.textX = nx;
                        draggingText.textY = ny;
                        invalidate();
                        return true;
                    }
                    return false;
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_CANCEL:
                    if (draggingText != null) {
                        draggingText = null;
                        if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(false);
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        switch (event.getAction()) {
            case MotionEvent.ACTION_DOWN:
                if (!imageRect.contains(x, y)) return false;
                if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(true);
                float widthFrac = (drawMode == MODE_MOSAIC) ? 0.068f
                        : (drawMode == MODE_HIGHLIGHTER ? 0.052f : 0.012f);
                activeStroke = new DoodleOp(drawMode, penColor, widthFrac);
                activeStroke.points.add(new PointF(nx, ny));
                ops.add(activeStroke);
                invalidate();
                return true;

            case MotionEvent.ACTION_MOVE:
                if (activeStroke != null) {
                    activeStroke.points.add(new PointF(nx, ny));
                    invalidate();
                    return true;
                }
                return false;

            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_CANCEL:
                activeStroke = null;
                if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(false);
                invalidate();
                return true;

            default:
                return super.onTouchEvent(event);
        }
    }

    private DoodleOp findTextOpNear(float x, float y) {
        float w = imageRect.width();
        float h = imageRect.height();
        for (int i = ops.size() - 1; i >= 0; i--) {
            DoodleOp op = ops.get(i);
            if (!op.isText) continue;
            float tx = imageRect.left + op.textX * w;
            float ty = imageRect.top + op.textY * h;
            if (Math.hypot(x - tx, y - ty) <= 72f) {
                return op;
            }
        }
        return null;
    }

    /**
     * Exports the full-resolution document Bitmap with all pen strokes, highlights,
     * 14x14 mosaic pixelation redactions, and text overlays baked in cleanly.
     */
    public Bitmap exportAnnotatedBitmap() {
        if (baseBitmap == null) return null;
        if (ops.isEmpty()) return baseBitmap.copy(Bitmap.Config.ARGB_8888, true);
        Bitmap out = baseBitmap.copy(Bitmap.Config.ARGB_8888, true);
        Canvas c = new Canvas(out);
        drawOpsOnCanvas(c, new RectF(0f, 0f, out.getWidth(), out.getHeight()), 1f);
        return out;
    }
}
