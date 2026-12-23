#include <unistd.h>
#include <cstring>
#include "bridge_input.h"

static JavaVM *g_jvm = nullptr;
static jclass g_driver_clz = nullptr;
static jmethodID g_touch_down_method = nullptr;
static jmethodID g_touch_move_method = nullptr;
static jmethodID g_touch_up_method = nullptr;
static jmethodID g_key_down_method = nullptr;
static jmethodID g_key_up_method = nullptr;
static jmethodID g_start_app_method = nullptr;
static jmethodID g_stop_app_method = nullptr;
static jmethodID g_input_text_method = nullptr;

/* 超出的直接拒：binder 事务缓冲一共才 1MB，文本还要再过一次跨进程调用 */
static constexpr size_t kMaxInputTextBytes = 16 * 1024;

/* upcall 落到 DriverClass -> InputControlUtils/ActivityUtils，那边全是对隐藏 API 的反射，
 * 各家 ROM 上抛异常是常态。异常挂在 JNIEnv 上不清掉，下一次 JNI 调用就是未定义行为——
 * 实测表现为下一轮 upcall 开头的 NewStringUTF 里 SIGSEGV。每次 upcall 后必须清。 */
static int FinishUpcall(JNIEnv *env, jboolean result, const char *context) {
    if (CheckJNIException(env, context)) {
        return -1;
    }
    return result ? 0 : -1;
}

static int
UpcallInputControl(JNIEnv *env, MethodType method, int x, int y, int contact, int keyCode,
                   int displayId) {
    if (!env || !g_driver_clz) {
        return -1;
    }

    switch (method) {
        case TOUCH_DOWN:
            return FinishUpcall(env,
                                env->CallStaticBooleanMethod(g_driver_clz, g_touch_down_method, x,
                                                             y, contact, displayId),
                                "DriverClass.touchDown");
        case TOUCH_MOVE:
            return FinishUpcall(env,
                                env->CallStaticBooleanMethod(g_driver_clz, g_touch_move_method, x,
                                                             y, contact, displayId),
                                "DriverClass.touchMove");
        case TOUCH_UP:
            return FinishUpcall(env,
                                env->CallStaticBooleanMethod(g_driver_clz, g_touch_up_method, x, y,
                                                             contact, displayId),
                                "DriverClass.touchUp");
        case KEY_DOWN:
            return FinishUpcall(env,
                                env->CallStaticBooleanMethod(g_driver_clz, g_key_down_method,
                                                             keyCode, displayId),
                                "DriverClass.keyDown");
        case KEY_UP:
            return FinishUpcall(env,
                                env->CallStaticBooleanMethod(g_driver_clz, g_key_up_method, keyCode,
                                                             displayId),
                                "DriverClass.keyUp");
        default:
            return -1;
    }
}

static int UpcallStartApp(JNIEnv *env, const char *packageName, int displayId, bool forceStop) {
    if (!env || !packageName || !g_driver_clz || !g_start_app_method) {
        LOGE("UpcallStartApp: not ready env=%p pkg=%p clz=%p mid=%p",
             (void *) env, (void *) packageName, (void *) g_driver_clz, (void *) g_start_app_method);
        return -1;
    }

    /* 上游传进来的是 std::string::c_str()，理论上带 NUL；出过越界读就把长度打出来定位 */
    LOGI("UpcallStartApp: env=%p len=%zu display=%d forceStop=%d",
         (void *) env, strnlen(packageName, 4096), displayId, (int) forceStop);

    jstring jPackageName = env->NewStringUTF(packageName);
    if (!jPackageName || CheckJNIException(env, "NewStringUTF(packageName)")) {
        return -1;
    }
    jboolean result = env->CallStaticBooleanMethod(g_driver_clz, g_start_app_method, jPackageName,
                                                   displayId, static_cast<jboolean>(forceStop));
    int ret = FinishUpcall(env, result, "DriverClass.startApp");
    env->DeleteLocalRef(jPackageName);
    return ret;
}

static int UpcallStopApp(JNIEnv *env, const char *packageName, int displayId) {
    if (!env || !packageName || !g_driver_clz || !g_stop_app_method) {
        LOGE("UpcallStopApp: not ready env=%p pkg=%p clz=%p mid=%p",
             (void *) env, (void *) packageName, (void *) g_driver_clz, (void *) g_stop_app_method);
        return -1;
    }

    LOGI("UpcallStopApp: env=%p len=%zu display=%d",
         (void *) env, strnlen(packageName, 4096), displayId);

    jstring jPackageName = env->NewStringUTF(packageName);
    if (!jPackageName || CheckJNIException(env, "NewStringUTF(packageName)")) {
        return -1;
    }
    jboolean result = env->CallStaticBooleanMethod(g_driver_clz, g_stop_app_method, jPackageName,
                                                   displayId);
    int ret = FinishUpcall(env, result, "DriverClass.stopApp");
    env->DeleteLocalRef(jPackageName);
    return ret;
}

/* 按字节交给 Java 解码：NewStringUTF 只收 Modified UTF-8，emoji 这类 4 字节字符在 CheckJNI 下直接 abort */
static int UpcallInputText(JNIEnv *env, const char *text, int displayId) {
    if (!env || !text || !g_driver_clz || !g_input_text_method) {
        LOGE("UpcallInputText: not ready env=%p text=%p clz=%p mid=%p",
             (void *) env, (void *) text, (void *) g_driver_clz, (void *) g_input_text_method);
        return -1;
    }
    size_t len = strnlen(text, kMaxInputTextBytes + 1);
    if (len > kMaxInputTextBytes) {
        LOGE("UpcallInputText: text longer than %zu bytes, rejected", kMaxInputTextBytes);
        return -1;
    }
    // 文本可能是密码，日志只记长度
    LOGI("UpcallInputText: bytes=%zu display=%d", len, displayId);

    jbyteArray bytes = env->NewByteArray(static_cast<jsize>(len));
    if (!bytes || CheckJNIException(env, "NewByteArray(text)")) {
        return -1;
    }
    env->SetByteArrayRegion(bytes, 0, static_cast<jsize>(len), reinterpret_cast<const jbyte *>(text));
    if (CheckJNIException(env, "SetByteArrayRegion(text)")) {
        env->DeleteLocalRef(bytes);
        return -1;
    }
    jboolean result = env->CallStaticBooleanMethod(g_driver_clz, g_input_text_method, bytes, displayId);
    int ret = FinishUpcall(env, result, "DriverClass.inputText");
    env->DeleteLocalRef(bytes);
    return ret;
}

bool InitInputBridge(JavaVM *vm, JNIEnv *env, const char *driverClassName) {
    g_jvm = vm;
    LOGI("InitInputBridge: vm=%p env=%p class=%s", (void *) vm, (void *) env, driverClassName);
    if (!env || !driverClassName) {
        return false;
    }

    jclass driverClass = env->FindClass(driverClassName);
    if (!driverClass || CheckJNIException(env, "FindClass(driverClassName)")) {
        return false;
    }

    g_driver_clz = static_cast<jclass>(env->NewGlobalRef(driverClass));
    env->DeleteLocalRef(driverClass);
    if (!g_driver_clz) {
        return false;
    }

    g_touch_down_method = env->GetStaticMethodID(g_driver_clz, "touchDown", "(IIII)Z");
    g_touch_move_method = env->GetStaticMethodID(g_driver_clz, "touchMove", "(IIII)Z");
    g_touch_up_method = env->GetStaticMethodID(g_driver_clz, "touchUp", "(IIII)Z");
    g_key_down_method = env->GetStaticMethodID(g_driver_clz, "keyDown", "(II)Z");
    g_key_up_method = env->GetStaticMethodID(g_driver_clz, "keyUp", "(II)Z");
    g_start_app_method = env->GetStaticMethodID(g_driver_clz, "startApp", "(Ljava/lang/String;IZ)Z");
    g_stop_app_method = env->GetStaticMethodID(g_driver_clz, "stopApp", "(Ljava/lang/String;I)Z");
    g_input_text_method = env->GetStaticMethodID(g_driver_clz, "inputText", "([BI)Z");

    if (CheckJNIException(env, "GetStaticMethodID(DriverClass)") ||
        !g_touch_down_method || !g_touch_move_method || !g_touch_up_method ||
        !g_key_down_method || !g_key_up_method || !g_start_app_method || !g_stop_app_method ||
        !g_input_text_method) {
        ReleaseInputBridge(env);
        return false;
    }

    return true;
}

void ReleaseInputBridge(JNIEnv *env) {
    g_touch_down_method = nullptr;
    g_touch_move_method = nullptr;
    g_touch_up_method = nullptr;
    g_key_down_method = nullptr;
    g_key_up_method = nullptr;
    g_start_app_method = nullptr;
    g_stop_app_method = nullptr;
    g_input_text_method = nullptr;

    if (g_driver_clz && env) {
        env->DeleteGlobalRef(g_driver_clz);
    }
    g_driver_clz = nullptr;
    g_jvm = nullptr;
}
// JNA callback 发力了不得不这样做了
struct JniThreadDetacher {
    bool armed = false;

    ~JniThreadDetacher() {
        if (armed && g_jvm) {
            g_jvm->DetachCurrentThread();
        }
    }
};


static JNIEnv *GetJNIEnv() {
    if (!g_jvm) {
        return nullptr;
    }
    JNIEnv *env = nullptr;
    if (g_jvm->GetEnv(reinterpret_cast<void **>(&env), JNI_VERSION_1_6) == JNI_OK && env) {
        return env;
    }
    if (g_jvm->AttachCurrentThreadAsDaemon(&env, nullptr) != JNI_OK || !env) {
        LOGE("GetJNIEnv: attach failed for thread %d", gettid());
        return nullptr;
    }
    thread_local JniThreadDetacher detacher;
    detacher.armed = true;
    return env;
}

BRIDGE_API int DispatchInputMessage(MethodParam param) {
    LOGD("DispatchInputMessage: method=%d display_id=%d", param.method, param.display_id);

    auto *env = GetJNIEnv();
    if (!env) {
        return -1;
    }

    switch (param.method) {
        // contact 是 fw v5.13.0-beta.3（#1447）起才进 TouchArgs 的字段；更旧的 fw 值初始化整个 MethodParam，这里恒为 0，退化成单指
        case TOUCH_DOWN:
            return UpcallInputControl(env, TOUCH_DOWN, param.args.touch.p.x, param.args.touch.p.y,
                                      param.args.touch.contact, 0, param.display_id);
        case TOUCH_MOVE:
            return UpcallInputControl(env, TOUCH_MOVE, param.args.touch.p.x, param.args.touch.p.y,
                                      param.args.touch.contact, 0, param.display_id);
        case TOUCH_UP:
            return UpcallInputControl(env, TOUCH_UP, param.args.touch.p.x, param.args.touch.p.y,
                                      param.args.touch.contact, 0, param.display_id);
        case KEY_DOWN:
            return UpcallInputControl(env, KEY_DOWN, 0, 0, 0, param.args.key.key_code,
                                      param.display_id);
        case KEY_UP:
            return UpcallInputControl(env, KEY_UP, 0, 0, 0, param.args.key.key_code,
                                      param.display_id);
        case START_GAME:
            return UpcallStartApp(env, param.args.start_game.package_name, param.display_id,
                                  param.args.start_game.force_stop != 0);
        case STOP_GAME:
            return UpcallStopApp(env, param.args.stop_game.client_type, param.display_id);
        case INPUT:
            return UpcallInputText(env, param.args.input.text, param.display_id);
        default:
            LOGE("DispatchInputMessage: unknown method=%d", param.method);
            return -1;
    }
}
