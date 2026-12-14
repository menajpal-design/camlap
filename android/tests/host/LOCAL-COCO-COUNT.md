# Optional offline object counting on Android

In Count, select **অফলাইন AI গণনা · ঐচ্ছিক**, choose the original local FP32
SSD-MobileNet V1 opset 12 ONNX model, then choose one of the nine listed categories.
The file picker requests local-only access and Cam Lab makes no download request.
A valid file is 29,461,455 bytes with SHA-256
`b8fba5e404077d4048d27fcd1667e85e27e192eb9bf51e696c46a3acd7d21058`.
The model is not packaged or copied into app storage; selection lasts for this
screen session and the file is reverified before each inference. ONNX Runtime
telemetry is disabled for the CPU path. Results are suggestions, with explicit
approval before replacing pins; blank results, errors and missing models leave
existing pins intact. The separately labeled shape counter is not semantic AI.

For model provenance, public reference fixture licensing and limitations, see the
[Windows fixture documentation](../../../desktop/tests/coco-object/README.md).
Ordinary host policy checks do not require the model or runtime:

    sh android/tests/host/test-local-coco-count.sh

To exercise the exact Java CPU inference source on a host JVM, independently
obtain ONNX Runtime 1.19.2 Java CPU JAR, the pinned model and the unmodified 640×480
COCO fixture cited above (none is checked in):

    sh android/tests/host/test-local-coco-count.sh ort.jar ssd_mobilenet_v1_12.onnx coco_sample.png

The host smoke uses two cat thresholds and a white fixture, not phone GPU/NPU or
camera performance, nor accuracy across the other categories. No Android device
inference or provider behavior is implied by passing it.
