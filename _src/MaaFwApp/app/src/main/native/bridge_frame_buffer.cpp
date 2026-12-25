#include "bridge_frame_buffer.h"

#include "bridge_capture.h"
#include "bridge_pixels.h"

#include <android/bitmap.h>

#include <atomic>
#include <chrono>
#include <climits>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <mutex>
#include <thread>

namespace {

constexpr int kMaxGeometryLogs = 8;

struct FrameGeometry {
    int32_t image_w = 0;
    int32_t image_h = 0;
    uint32_t ahb_w = 0;
    uint32_t ahb_h = 0;
    uint32_t stride = 0;
    uint32_t format = 0;

    bool operator==(const FrameGeometry &o) const {
        return image_w == o.image_w && image_h == o.image_h && ahb_w == o.ahb_w &&
               ahb_h == o.ahb_h && stride == o.stride && format == o.format;
    }
};

} // namespace

static FrameBuffer g_buffers[FRAME_BUFFER_COUNT] = {};
static std::atomic<int> g_buffer_states[FRAME_BUFFER_COUNT] = {
        FRAME_STATE_FREE, FRAME_STATE_FREE, FRAME_STATE_FREE
};
static std::atomic<int> g_reader_counts[FRAME_BUFFER_COUNT] = {0, 0, 0};
static std::atomic<FrameBuffer *> g_read_buffer{nullptr};
static std::atomic<int64_t> g_arrived_frame_count{0};
static std::atomic<int64_t> g_published_frame_id{0};
static std::atomic<bool> g_frame_buffers_initialized{false};
// ReleaseFrameBuffers 正在等的槽位，-1 为没在等
static std::atomic<int> g_release_slot{-1};
static int g_session_epoch = 0;
static FrameGeometry g_logged_geometry{};
static int g_geometry_logs = 0;
// 写者有两个：按需转换（消费端）与 BlankFrame。CommitWriteBuffer 先放开状态再发布，两步之间
// 另一个写者能把这块刚写好的缓冲抢去改写，所以写者之间串行；读者不拿这把锁
static std::mutex g_write_mutex;

// 首帧和尺寸变化时各记一条，WARN 保证默认日志环落盘
static void LogFrameGeometryLocked(const AHardwareBuffer_Desc &desc,
                                   int32_t imageWidth, int32_t imageHeight,
                                   int targetWidth, int targetHeight) {
    const FrameGeometry geometry{imageWidth, imageHeight, desc.width, desc.height, desc.stride, desc.format};
    if (g_geometry_logs >= kMaxGeometryLogs || geometry == g_logged_geometry) return;
    g_logged_geometry = geometry;
    ++g_geometry_logs;
    LOGW("Frame geometry: epoch=%d fb=%dx%d image=%dx%d ahb=%ux%u stride=%u fmt=0x%x usage=0x%llx",
         g_session_epoch, targetWidth, targetHeight, imageWidth, imageHeight,
         desc.width, desc.height, desc.stride, desc.format,
         static_cast<unsigned long long>(desc.usage));
}

static int GetBufferIndex(FrameBuffer *buf) {
    return buf->index;
}

static void ReleaseBuffer(FrameBuffer *buf) {
    if (!buf) {
        return;
    }
    if (buf->bgr_data) {
        free(buf->bgr_data);
        buf->bgr_data = nullptr;
    }
    buf->width = 0;
    buf->height = 0;
    buf->bgr_size = 0;
    buf->frame_count = 0;
}

static void MarkBufferFree(FrameBuffer *buf) {
    int idx = GetBufferIndex(buf);
    if (idx >= 0) {
        g_buffer_states[idx].store(FRAME_STATE_FREE, std::memory_order_release);
    }
}

// 缓冲正在拆时不发布，返回 false
static bool CommitWriteBuffer(FrameBuffer *buf) {
    int idx = GetBufferIndex(buf);
    if (idx < 0) {
        return false;
    }
    g_buffer_states[idx].store(FRAME_STATE_FREE, std::memory_order_release);
    if (!g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        return false;
    }
    g_read_buffer.store(buf, std::memory_order_release);
    return true;
}

static FrameBuffer *AcquireWriteBuffer() {
    if (!g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        return nullptr;
    }

    FrameBuffer *currentReadBuffer = g_read_buffer.load(std::memory_order_acquire);
    for (int i = 0; i < FRAME_BUFFER_COUNT; ++i) {
        FrameBuffer *candidate = &g_buffers[i];
        if (candidate == currentReadBuffer ||
            g_reader_counts[i].load(std::memory_order_acquire) > 0) {
            continue;
        }

        int expected = FRAME_STATE_FREE;
        if (!g_buffer_states[i].compare_exchange_strong(expected, FRAME_STATE_WRITING,
                                                        std::memory_order_acq_rel)) {
            continue;
        }

        if (g_reader_counts[i].load(std::memory_order_acquire) > 0 ||
            g_read_buffer.load(std::memory_order_acquire) == candidate ||
            !g_frame_buffers_initialized.load(std::memory_order_acquire)) {
            g_buffer_states[i].store(FRAME_STATE_FREE, std::memory_order_release);
            continue;
        }
        return candidate;
    }
    return nullptr;
}

static constexpr int WRITE_BUFFER_ATTEMPTS = 20;
static constexpr auto WRITE_BUFFER_RETRY_INTERVAL = std::chrono::microseconds(500);

// 两块非当前缓冲都被读者占着时等一等：真帧等不到下次取帧会重试，黑帧等不到这次就不换
static FrameBuffer *AcquireWriteBufferPatiently() {
    for (int attempt = 0; attempt < WRITE_BUFFER_ATTEMPTS; ++attempt) {
        if (FrameBuffer *buf = AcquireWriteBuffer()) {
            return buf;
        }
        if (!g_frame_buffers_initialized.load(std::memory_order_acquire)) {
            return nullptr;
        }
        std::this_thread::sleep_for(WRITE_BUFFER_RETRY_INTERVAL);
    }
    return nullptr;
}

static const FrameBuffer *LockCurrentFrame() {
    if (!g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        return nullptr;
    }

    for (int attempt = 0; attempt < 3; ++attempt) {
        FrameBuffer *frame = g_read_buffer.load(std::memory_order_acquire);
        if (!frame || frame->frame_count == 0) {
            return nullptr;
        }

        int idx = GetBufferIndex(frame);
        if (idx < 0) {
            return nullptr;
        }

        g_reader_counts[idx].fetch_add(1, std::memory_order_acquire);
        if (g_read_buffer.load(std::memory_order_acquire) != frame ||
            !g_frame_buffers_initialized.load(std::memory_order_acquire)) {
            g_reader_counts[idx].fetch_sub(1, std::memory_order_release);
            continue;
        }

        if (g_buffer_states[idx].load(std::memory_order_acquire) == FRAME_STATE_WRITING) {
            bool ready = false;
            for (int spin = 0; spin < 500; ++spin) {
                if (g_buffer_states[idx].load(std::memory_order_acquire) != FRAME_STATE_WRITING) {
                    ready = true;
                    break;
                }
            }
            if (!ready) {
                g_reader_counts[idx].fetch_sub(1, std::memory_order_release);
                return nullptr;
            }
        }

        return frame;
    }
    return nullptr;
}

static void UnlockFrame(const FrameBuffer *frame) {
    if (!frame) {
        return;
    }

    int idx = GetBufferIndex(const_cast<FrameBuffer *>(frame));
    if (idx >= 0) {
        g_reader_counts[idx].fetch_sub(1, std::memory_order_release);
    }
}

// 0 被 LockCurrentFrame 当成无效帧，黑帧要能被读到就得另取一个值
static constexpr int64_t BLANK_FRAME_COUNT = -1;

static void FillBlankFrame(FrameBuffer *buf) {
    memset(buf->bgr_data, 0, buf->bgr_size);
    buf->frame_count = BLANK_FRAME_COUNT;
}

void InitFrameBuffers(int width, int height) {
    if (width <= 0 || height <= 0 || width > INT_MAX / 3) {
        LOGE("InitFrameBuffers: invalid dimensions %dx%d", width, height);
        return;
    }
    const size_t stride = static_cast<size_t>(width) * 3u;
    const size_t heightSz = static_cast<size_t>(height);
    if (heightSz > SIZE_MAX / stride) {
        LOGE("InitFrameBuffers: bgrSize overflow %dx%d", width, height);
        return;
    }
    const size_t bgrSize = stride * heightSz;

    if (g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        ReleaseFrameBuffers();
    }

    std::lock_guard<std::mutex> lock(g_write_mutex);
    for (int i = 0; i < FRAME_BUFFER_COUNT; ++i) {
        FrameBuffer &buf = g_buffers[i];
        ReleaseBuffer(&buf);
        if (posix_memalign(reinterpret_cast<void **>(&buf.bgr_data), 64, bgrSize) != 0) {
            LOGE("InitFrameBuffers: posix_memalign failed at index=%d", i);
            for (int j = 0; j <= i; ++j) {
                ReleaseBuffer(&g_buffers[j]);
                g_buffer_states[j].store(FRAME_STATE_FREE, std::memory_order_release);
                g_reader_counts[j].store(0, std::memory_order_release);
            }
            g_read_buffer.store(nullptr, std::memory_order_release);
            g_arrived_frame_count.store(0, std::memory_order_release);
            g_published_frame_id.store(0, std::memory_order_release);
            return;
        }

        buf.index = i;
        buf.width = width;
        buf.height = height;
        buf.bgr_size = bgrSize;
        buf.frame_count = 0;
        g_buffer_states[i].store(FRAME_STATE_FREE, std::memory_order_release);
        g_reader_counts[i].store(0, std::memory_order_release);
    }

    ++g_session_epoch;
    g_logged_geometry = FrameGeometry{};
    g_geometry_logs = 0;

    FrameBuffer &seed = g_buffers[0];
    FillBlankFrame(&seed);
    g_read_buffer.store(&seed, std::memory_order_release);
    g_arrived_frame_count.store(0, std::memory_order_release);
    g_published_frame_id.store(0, std::memory_order_release);
    g_frame_buffers_initialized.store(true, std::memory_order_release);
    LOGI("InitFrameBuffers: Success epoch=%d %dx%d, seeded a blank frame", g_session_epoch, width, height);
}

void ReleaseFrameBuffers() {
    g_frame_buffers_initialized.store(false, std::memory_order_release);
    g_read_buffer.store(nullptr, std::memory_order_release);

    std::lock_guard<std::mutex> lock(g_write_mutex);
    for (int i = 0; i < FRAME_BUFFER_COUNT; ++i) {
        g_release_slot.store(i, std::memory_order_release);
        while (g_buffer_states[i].load(std::memory_order_acquire) == FRAME_STATE_WRITING ||
               g_reader_counts[i].load(std::memory_order_acquire) > 0) {
            std::this_thread::yield();
        }

        ReleaseBuffer(&g_buffers[i]);
        g_buffer_states[i].store(FRAME_STATE_FREE, std::memory_order_release);
        g_reader_counts[i].store(0, std::memory_order_release);
    }
    g_release_slot.store(-1, std::memory_order_release);

    g_read_buffer.store(nullptr, std::memory_order_release);
    g_arrived_frame_count.store(0, std::memory_order_release);
    g_published_frame_id.store(0, std::memory_order_release);
}

std::string DescribeFrameBufferRelease() {
    const int slot = g_release_slot.load(std::memory_order_acquire);
    if (slot < 0 || slot >= FRAME_BUFFER_COUNT) {
        return {};
    }
    char buf[96];
    snprintf(buf, sizeof(buf), "slot=%d state=%d readers=%d", slot,
             g_buffer_states[slot].load(std::memory_order_acquire),
             g_reader_counts[slot].load(std::memory_order_acquire));
    return buf;
}

void PublishArrivedFrame(int64_t frameId) {
    if (frameId <= 0) {
        return;
    }
    g_arrived_frame_count.store(frameId, std::memory_order_release);
}

bool WriteHardwareBufferToFrame(AHardwareBuffer *buffer, int64_t frameId,
                                int32_t imageWidth, int32_t imageHeight) {
    if (!buffer || frameId <= 0 || !g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        return false;
    }

    std::lock_guard<std::mutex> lock(g_write_mutex);
    if (!g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        return false;
    }
    if (g_published_frame_id.load(std::memory_order_acquire) >= frameId) {
        return true;
    }

    const int targetWidth = g_buffers[0].width;
    const int targetHeight = g_buffers[0].height;
    AHardwareBuffer_Desc desc{};
    AHardwareBuffer_describe(buffer, &desc);
    LogFrameGeometryLocked(desc, imageWidth, imageHeight, targetWidth, targetHeight);
    if (desc.width < static_cast<uint32_t>(targetWidth) ||
        desc.height < static_cast<uint32_t>(targetHeight) ||
        desc.stride < desc.width ||
        desc.stride > static_cast<uint32_t>(SIZE_MAX / 4u)) {
        return false;
    }

    FrameBuffer *target = AcquireWriteBufferPatiently();
    if (!target) {
        return false;
    }

    void *srcAddr = nullptr;
    if (AHardwareBuffer_lock(buffer, AHARDWAREBUFFER_USAGE_CPU_READ_OFTEN, -1, nullptr,
                             &srcAddr) != 0) {
        MarkBufferFree(target);
        return false;
    }
    if (!srcAddr) {
        AHardwareBuffer_unlock(buffer, nullptr);
        MarkBufferFree(target);
        return false;
    }

    ProcessFrameDataV2(static_cast<uint8_t *>(srcAddr), target->bgr_data, target->width,
                       target->height, static_cast<size_t>(desc.stride) * 4u);
    AHardwareBuffer_unlock(buffer, nullptr);

    target->frame_count = frameId;
    if (!CommitWriteBuffer(target)) {
        return false;
    }
    g_published_frame_id.store(frameId, std::memory_order_release);
    return true;
}

int64_t GetFrameCount() {
    return g_arrived_frame_count.load(std::memory_order_acquire);
}

bool BlankFrame(int64_t expectedFrameCount) {
    if (!g_frame_buffers_initialized.load(std::memory_order_acquire)) {
        return false;
    }

    std::lock_guard<std::mutex> lock(g_write_mutex);
    // 调用方下结论之后来过真帧：那一帧才是屏上现在的样子，盖成黑帧它又不再重绘就一直黑下去
    if (g_arrived_frame_count.load(std::memory_order_acquire) != expectedFrameCount ||
        g_published_frame_id.load(std::memory_order_acquire) > expectedFrameCount) {
        return false;
    }

    const FrameBuffer *current = LockCurrentFrame();
    if (!current) {
        return false;
    }
    const bool alreadyBlank = current->frame_count == BLANK_FRAME_COUNT &&
                              g_published_frame_id.load(std::memory_order_acquire) >= expectedFrameCount;
    UnlockFrame(current);
    if (alreadyBlank) {
        return false;
    }

    FrameBuffer *blank = AcquireWriteBufferPatiently();
    if (!blank) {
        return false;
    }
    // 不动 g_arrived_frame_count：awaitFirstFrame 与帧率估算都拿它当「来过真帧」
    FillBlankFrame(blank);
    if (!CommitWriteBuffer(blank)) {
        return false;
    }
    g_published_frame_id.store(expectedFrameCount, std::memory_order_release);
    return true;
}

BRIDGE_API FrameInfo GetLockedPixels() {
    FrameInfo result = {0};
    // 同进程按需转换：只有识别或截图来取帧时才把最新 AImage 转成 BGR
    EnsureLatestFrameConverted();
    const FrameBuffer *frame = LockCurrentFrame();
    if (!frame) {
        return result;
    }

    if (!frame->bgr_data) {
        UnlockFrame(frame);
        return result;
    }

    result.width = frame->width;
    result.height = frame->height;
    result.stride = frame->width * 3;
    result.length = static_cast<uint32_t>(frame->bgr_size);
    result.data = frame->bgr_data;
    result.frame_ref = const_cast<FrameBuffer *>(frame);
    return result;
}

BRIDGE_API int UnlockPixels(FrameInfo info) {
    if (info.frame_ref) {
        UnlockFrame(reinterpret_cast<const FrameBuffer *>(info.frame_ref));
    }
    return 0;
}

static jobject BuildArgb8888BitmapFromBgr(JNIEnv *env, const uint8_t *bgr, int width, int height) {
    jclass bitmapClass = env->FindClass("android/graphics/Bitmap");
    jclass configClass = env->FindClass("android/graphics/Bitmap$Config");
    if (!bitmapClass || !configClass) {
        env->ExceptionClear();
        return nullptr;
    }

    jfieldID argb8888Field = env->GetStaticFieldID(
            configClass, "ARGB_8888", "Landroid/graphics/Bitmap$Config;");
    jmethodID createBitmapMethod = env->GetStaticMethodID(
            bitmapClass, "createBitmap",
            "(IILandroid/graphics/Bitmap$Config;)Landroid/graphics/Bitmap;");
    if (!argb8888Field || !createBitmapMethod) {
        env->ExceptionClear();
        return nullptr;
    }

    jobject argb8888Config = env->GetStaticObjectField(configClass, argb8888Field);
    if (!argb8888Config) {
        env->ExceptionClear();
        return nullptr;
    }

    jobject bitmap = env->CallStaticObjectMethod(bitmapClass, createBitmapMethod, width, height,
                                                 argb8888Config);
    if (env->ExceptionCheck()) {
        // createBitmap 可能因 OOM 抛异常，清除后按失败处理
        env->ExceptionClear();
        return nullptr;
    }
    if (!bitmap) {
        return nullptr;
    }

    void *pixels = nullptr;
    if (AndroidBitmap_lockPixels(env, bitmap, &pixels) != ANDROID_BITMAP_RESULT_SUCCESS ||
        !pixels) {
        return nullptr;
    }

    AndroidBitmapInfo info;
    if (AndroidBitmap_getInfo(env, bitmap, &info) != ANDROID_BITMAP_RESULT_SUCCESS) {
        AndroidBitmap_unlockPixels(env, bitmap);
        return nullptr;
    }

    uint8_t *dst = static_cast<uint8_t *>(pixels);
    const uint8_t *src = bgr;
    const size_t srcRowBytes = static_cast<size_t>(width) * 3u;
    for (int y = 0; y < height; ++y) {
        const uint8_t *s = src + static_cast<size_t>(y) * srcRowBytes;
        uint8_t *d = dst + static_cast<size_t>(y) * info.stride;
        for (int x = 0; x < width; ++x) {
            d[0] = s[2];
            d[1] = s[1];
            d[2] = s[0];
            d[3] = 255;
            s += 3;
            d += 4;
        }
    }
    AndroidBitmap_unlockPixels(env, bitmap);
    return bitmap;
}

jobject CreateFrameBufferBitmap(JNIEnv *env) {
    FrameInfo frame = GetLockedPixels();
    if (!frame.data || frame.width == 0 || frame.height == 0 || frame.length == 0) {
        UnlockPixels(frame);
        return nullptr;
    }

    // 拷出 BGR 数据后立即解锁，把持锁时间压到一次 memcpy，避免和采集 / MAA core 抢缓冲区
    auto *bgrCopy = static_cast<uint8_t *>(malloc(frame.length));
    if (!bgrCopy) {
        UnlockPixels(frame);
        return nullptr;
    }
    memcpy(bgrCopy, frame.data, frame.length);
    const int width = static_cast<int>(frame.width);
    const int height = static_cast<int>(frame.height);
    UnlockPixels(frame);

    // 此时已不持有帧锁，bitmap 分配/转换不再阻塞采集
    jobject bitmap = BuildArgb8888BitmapFromBgr(env, bgrCopy, width, height);
    free(bgrCopy);
    return bitmap;
}
