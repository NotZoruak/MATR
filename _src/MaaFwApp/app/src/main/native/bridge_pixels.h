#ifndef MAAFW_BRIDGE_PIXELS_H
#define MAAFW_BRIDGE_PIXELS_H

#include <cstddef>
#include <cstdint>

// RGBA_8888 → 紧密 BGR，src_stride 单位字节，输入输出不可重叠
void ProcessFrameDataV2(const uint8_t *__restrict src, uint8_t *__restrict dst_bgr,
                        int width, int height, size_t src_stride);

#endif // MAAFW_BRIDGE_PIXELS_H
