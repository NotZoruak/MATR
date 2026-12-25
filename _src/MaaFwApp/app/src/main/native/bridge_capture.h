#ifndef BRIDGE_CAPTURE_H
#define BRIDGE_CAPTURE_H

#include "bridge_internal.h"

#include <media/NdkImage.h>

#include <memory>
#include <string>

using ImagePtr = std::shared_ptr<AImage>;

jobject SetupNativeCapturer(JNIEnv *env, int width, int height);
void ReleaseNativeCapturer();
bool EnsureLatestFrameConverted();
// 没有或正在收尾时为空
ImagePtr PeekLatestImage();
void DiscardPendingCaptureFrame(int64_t expectedFrameCount);

// 采集收尾停在哪一步，没在收尾返回空串；卡死诊断用，不加锁
std::string DescribeReleaseStage();

#endif // BRIDGE_CAPTURE_H
