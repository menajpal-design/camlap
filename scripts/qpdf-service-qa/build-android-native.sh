#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

abi=${1:-}
case "$abi" in
  arm64-v8a) triple=aarch64-linux-android ;;
  x86_64) triple=x86_64-linux-android ;;
  *) printf 'Unsupported diagnostic ABI: %s\n' "$abi" >&2; exit 2 ;;
esac
readonly abi triple
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
readonly api=24 ndk_revision=29.0.14206865
sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}
[[ -n "$sdk" ]] || { echo "Android SDK location not set" >&2; exit 1; }
ndk="$sdk/ndk/$ndk_revision"
[[ -r "$ndk/source.properties" ]] || { echo "Exact official NDK $ndk_revision must already be installed" >&2; exit 1; }
actual_ndk=$(sed -n 's/^Pkg.Revision[[:space:]]*=[[:space:]]*//p' "$ndk/source.properties")
[[ "$actual_ndk" == "$ndk_revision" ]] || { echo "Unexpected NDK revision: $actual_ndk" >&2; exit 1; }
tools="$ndk/toolchains/llvm/prebuilt/linux-x86_64/bin"
compiler="$tools/${triple}${api}-clang++"
toolchain="$ndk/build/cmake/android.toolchain.cmake"
[[ -x "$compiler" && -x "$tools/llvm-readelf" && -x "$tools/llvm-nm" && -r "$toolchain" ]]
work=$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/camlab-qpdf-abi-XXXXXX")
trap 'rm -rf -- "$work"' EXIT
df -h "$work"
free_kib=$(df -Pk "$work" | awk 'NR==2 {print $4}')
[[ "$free_kib" =~ ^[0-9]+$ && "$free_kib" -ge 3145728 ]] || { echo "Need at least 3 GiB free for diagnostic matrix job" >&2; exit 1; }
printf 'Diagnostic only: NDK %s, Android API %s, ABI %s\n' "$ndk_revision" "$api" "$abi"
cmake --version
ninja --version
"$compiler" --version

fetch() {
  local url=$1 path=$2 bytes=$3 digest=$4
  curl --disable --proto '=https' --proto-redir '=https' --tlsv1.2     --fail --location --silent --show-error --connect-timeout 20 --max-time 240     --max-filesize "$bytes" "$url" --output "$path"
  [[ $(wc -c < "$path") -eq "$bytes" ]] || { echo "Source archive size mismatch" >&2; exit 1; }
  printf '%s  %s\n' "$digest" "$path" | sha256sum --check -
}

fetch 'https://github.com/qpdf/qpdf/releases/download/v12.4.3/qpdf-12.4.3.tar.gz'   "$work/qpdf.tar.gz" 19734871 c65364f01a47bdbbe3347288fcb47974138192b780827ef815fc677429733563
fetch 'https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.1/libjpeg-turbo-3.2.1.tar.gz'   "$work/jpeg.tar.gz" 2549854 c27ad72a68da151177929aa969ae773a2da5ac2af9ce946079314fdac8cece7f
mkdir "$work/qpdf" "$work/jpeg"
tar -xzf "$work/qpdf.tar.gz" --strip-components=1 --no-same-owner -C "$work/qpdf"
tar -xzf "$work/jpeg.tar.gz" --strip-components=1 --no-same-owner -C "$work/jpeg"

common=(-G Ninja "-DCMAKE_TOOLCHAIN_FILE=$toolchain" "-DANDROID_ABI=$abi"
  "-DANDROID_PLATFORM=android-$api" -DANDROID_STL=c++_static -DCMAKE_BUILD_TYPE=Release
  -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DCMAKE_DISABLE_FIND_PACKAGE_PkgConfig=TRUE)
cmake -S "$work/jpeg" -B "$work/jpeg-build" "${common[@]}"   -DENABLE_SHARED=OFF -DENABLE_STATIC=ON -DWITH_SIMD=OFF
cmake --build "$work/jpeg-build" --target jpeg-static --parallel 2
jpeg_archive="$work/jpeg-build/libjpeg.a"
[[ -f "$jpeg_archive" ]]
# qpdf's CMake looks for public jpeglib.h in LIBJPEG_H_PATH; jconfig.h is generated.
# Keep both static dependency headers and archive from the same Android build.
mkdir "$work/jpeg-include"
cp "$work/jpeg/src/jpeglib.h" "$work/jpeg/src/jmorecfg.h" "$work/jpeg/src/jerror.h"   "$work/jpeg-build/jconfig.h" "$work/jpeg-include/"

cmake -S "$work/qpdf" -B "$work/qpdf-build" "${common[@]}"   -DBUILD_DOC=OFF -DBUILD_SHARED_LIBS=OFF -DBUILD_STATIC_LIBS=ON   -DUSE_IMPLICIT_CRYPTO=OFF -DALLOW_CRYPTO_NATIVE=ON -DREQUIRE_CRYPTO_NATIVE=ON   -DREQUIRE_CRYPTO_OPENSSL=OFF -DREQUIRE_CRYPTO_GNUTLS=OFF -DSTATIC_JPEG=ON   "-DLIBJPEG_LIB_PATH=$jpeg_archive" "-DLIBJPEG_H_PATH=$work/jpeg-include"
cmake --build "$work/qpdf-build" --target libqpdf --parallel 2
qpdf_archive="$work/qpdf-build/libqpdf/libqpdf.a"
[[ -f "$qpdf_archive" ]]
mkdir -p "$here/generated/jni/$abi"
output="$work/libcamlab_qpdf_service_qa.so"
"$compiler" -std=c++20 -O2 -fPIC -shared -static-libstdc++ \
  -I "$work/qpdf/include" -I "$work/qpdf-build/include" "$here/native/rotate.cc" "$here/native/jni.cc" \
  -Wl,--no-undefined,-z,noexecstack,-z,relro,-z,now \
  -Wl,-z,max-page-size=16384,-z,common-page-size=16384 \
  "-Wl,--version-script=$here/native/jni.map" -Wl,-soname,libcamlab_qpdf_service_qa.so \
  -Wl,--whole-archive "$qpdf_archive" -Wl,--no-whole-archive "$jpeg_archive" \
  -lz -lm -ldl -o "$output"
"$tools/llvm-readelf" -d "$output"
"$tools/llvm-readelf" -lW "$output"
"$tools/llvm-nm" -D --defined-only "$output"
wc -c "$output"
sha256sum "$output"
cp "$output" "$here/generated/jni/$abi/"
echo 'Local standalone diagnostic JNI only; not copied into Cam Lab.'
