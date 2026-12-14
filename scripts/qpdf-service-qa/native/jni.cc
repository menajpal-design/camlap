#include "rotate.hh"
#include <jni.h>

extern "C" JNIEXPORT jint JNICALL
Java_com_camlab_diagnostic_qpdf_RotationService_rotateFixture(
    JNIEnv*, jclass, jint input, jint output, jint page, jint delta)
{
    return rotate_fixture(input, output, page, delta);
}
