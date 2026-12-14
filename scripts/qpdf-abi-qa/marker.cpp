#include <jni.h>
#include <qpdf/QPDF.hh>

// Link and ABI evidence only. No descriptor/path, PDF load, edit, or app call sites.
extern "C" JNIEXPORT jint JNICALL
Java_com_camlab_diagnostics_QpdfAbiMarker_versionMarker(JNIEnv*, jclass)
{
    const auto version = QPDF::QPDFVersion();
    return version.empty() ? 0 : static_cast<jint>(version.front());
}
