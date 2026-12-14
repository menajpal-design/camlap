package com.camlab.studio;

import ai.onnxruntime.OnnxJavaType;
import ai.onnxruntime.OnnxTensor;
import ai.onnxruntime.OnnxValue;
import ai.onnxruntime.OrtEnvironment;
import ai.onnxruntime.OrtException;
import ai.onnxruntime.OrtSession;
import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.FloatBuffer;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.Semaphore;

final class LocalCocoDetector {
    private static final Semaphore RUNNING = new Semaphore(1);
    private LocalCocoDetector() {}

    static List<CocoCountPolicy.Hit> detect(InputStream model, ByteBuffer rgb, int width, int height,
                                            int category, float score) throws IOException, OrtException {
        CocoCountPolicy.validateInput(width, height, rgb.remaining(), category, score);
        if (!RUNNING.tryAcquire()) throw new IOException("Another count is running");
        try {
            byte[] verified = CocoCountPolicy.verify(model, true);
            OrtEnvironment env = OrtEnvironment.getEnvironment();
            env.setTelemetry(false);
            try (OrtSession.SessionOptions opts = new OrtSession.SessionOptions();
                 OnnxTensor tensor = OnnxTensor.createTensor(env, rgb, new long[]{1, height, width, 3}, OnnxJavaType.UINT8)) {
                opts.setIntraOpNumThreads(2);
                opts.setInterOpNumThreads(1);
                opts.setMemoryPatternOptimization(false);
                opts.setCPUArenaAllocator(false);
                try (OrtSession session = env.createSession(verified, opts);
                     OrtSession.Result out = session.run(Collections.singletonMap("inputs", tensor))) {
                    float[] boxes = floats(out, "detection_boxes", 400, 3, 4);
                    float[] scores = floats(out, "detection_scores", 100, 2, -1);
                    float[] classes = floats(out, "detection_classes", 100, 2, -1);
                    float[] count = floats(out, "num_detections", 1, 1, 1);
                    if (count.length != 1) throw new IOException("Invalid detection count");
                    return CocoCountPolicy.hits(count[0], boxes, scores, classes, category, score);
                }
            }
        } finally {
            RUNNING.release();
        }
    }

    private static float[] floats(OrtSession.Result result, String name, int max, int rank, int last)
            throws IOException {
        OnnxValue value = result.get(name).orElse(null);
        if (!(value instanceof OnnxTensor)) throw new IOException("Missing model output");
        OnnxTensor tensor = (OnnxTensor) value;
        long[] shape = tensor.getInfo().getShape();
        if (tensor.getInfo().type != OnnxJavaType.FLOAT || shape.length != rank
                || shape[0] != 1 || last >= 0 && shape[shape.length-1] != last)
            throw new IOException("Unexpected model tensor");
        FloatBuffer buffer = tensor.getFloatBuffer();
        if (buffer == null || buffer.remaining() > max) throw new IOException("Oversized model output");
        float[] values = new float[buffer.remaining()];
        buffer.get(values);
        return values;
    }
}
