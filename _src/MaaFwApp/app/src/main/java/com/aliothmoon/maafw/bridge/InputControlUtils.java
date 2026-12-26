package com.aliothmoon.maafw.bridge;

import android.os.RemoteException;
import android.os.SystemClock;
import android.view.Display;
import android.view.InputDevice;
import android.view.InputEvent;
import android.view.KeyCharacterMap;
import android.view.KeyEvent;
import android.view.MotionEvent;

import com.aliothmoon.maafw.ITouchEventCallback;
import com.aliothmoon.maafw.third.DisplayInfo;
import com.aliothmoon.maafw.third.Ln;
import com.aliothmoon.maafw.third.wrappers.InputManager;
import com.aliothmoon.maafw.third.wrappers.ServiceManager;

import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.atomic.AtomicInteger;


/**
 * 多指触控与按键注入：{@link TouchPointerSequence} 规划事件，{@link TouchInjectionSession} 按屏维护槽位
 */
public final class InputControlUtils {

    private static final String TAG = "InputControlUtils";
    private static final int DEFAULT_DEVICE_ID = 0;
    private static final int DEFAULT_SOURCE = InputDevice.SOURCE_TOUCHSCREEN;
    private static final long KEY_LOG_COOLDOWN_MS = 3_000L;
    private static final long DUMPSYS_RECOVERY_TIMEOUT_MS = 800L;
    private static final MotionEvent.PointerProperties[] POINTER_PROPERTIES =
            new MotionEvent.PointerProperties[TouchPointerSequence.MAX_CONTACTS];
    private static final MotionEvent.PointerCoords[] POINTER_COORDS =
            new MotionEvent.PointerCoords[TouchPointerSequence.MAX_CONTACTS];
    private static final String STAGE_SET_DISPLAY_ID = "SET_DISPLAY_ID";
    private static final String STAGE_INJECT = "INJECT_INPUT_EVENT";
    private static final ThreadLocal<String> LAST_FAILURE_OVERRIDE = new ThreadLocal<>();
    private static final Map<String, Long> KEY_FAILURE_LOG_TIMES = new HashMap<>();

    /**
     * DROPPED：目标 display 还在，系统却没收下事件，多是目标窗口这一刻不收触摸（加载、联网遮罩）；
     * FAILED：注入通路本身不可用（display 已回收、设不上 displayId、contact 越界、权限拒绝）
     */
    public enum TouchResult { DELIVERED, DROPPED, FAILED }

    private static InputManager manager;
    private static volatile ITouchEventCallback touchCallback;
    /**
     * 解锁注入期间 >0：失败日志不带键码与坐标、不回调触控预览，PIN 与手势轨迹不能进可导出的日志；
     * 进程级而非线程级，任务线程此刻的失败日志也会打出 slots
     */
    private static final AtomicInteger SENSITIVE_DEPTH = new AtomicInteger();
    private static final String REDACTED = "<redacted>";

    static {
        for (int i = 0; i < TouchPointerSequence.MAX_CONTACTS; i++) {
            MotionEvent.PointerProperties props = new MotionEvent.PointerProperties();
            props.toolType = MotionEvent.TOOL_TYPE_FINGER;
            POINTER_PROPERTIES[i] = props;
            POINTER_COORDS[i] = new MotionEvent.PointerCoords();
        }
    }

    private static final TouchInjectionSession TOUCH_SESSION = new TouchInjectionSession(
            new TouchTransport() {
                @Override
                public InjectResult injectMotion(
                        int displayId,
                        long downTimeMs,
                        long eventTimeMs,
                        int actionMasked,
                        int changingIndex,
                        List<TouchPointerSequence.Pointer> pointers,
                        int flags,
                        boolean waitForFinish
                ) {
                    boolean isUp = actionMasked == TouchPointerSequence.ACTION_UP
                            || actionMasked == TouchPointerSequence.ACTION_POINTER_UP;
                    int action = encodeAction(actionMasked, changingIndex);
                    int liftingIndex = isUp ? changingIndex : -1;
                    int mode = waitForFinish
                            ? InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH
                            : InputManager.INJECT_INPUT_EVENT_MODE_ASYNC;
                    MotionEvent event = obtainEvent(
                            pointers, downTimeMs, eventTimeMs, action, liftingIndex, flags);
                    long startMs = SystemClock.uptimeMillis();
                    TouchResult result = inject(event, pointers, displayId, mode, changingIndex);
                    long elapsedMs = SystemClock.uptimeMillis() - startMs;
                    String failure = result == TouchResult.DELIVERED ? null : getLastInjectFailure();
                    return new InjectResult(result, failure, elapsedMs);
                }

                @Override
                public void onPlanFailed(
                        TouchPointerSequence.Step step,
                        TouchPointerSequence.Kind kind,
                        int x,
                        int y,
                        int contact,
                        int displayId,
                        List<TouchPointerSequence.Pointer> currentSlots
                ) {
                    logPlanFailure(step, kind, x, y, contact, displayId, currentSlots);
                }

                @Override
                public List<Integer> queryStuckPointers(int displayId) {
                    InputDispatcherSnapshot snapshot =
                            InputVerifierDump.captureSnapshot(displayId, DUMPSYS_RECOVERY_TIMEOUT_MS);
                    if (snapshot == null) {
                        return Collections.emptyList();
                    }
                    return snapshot.getStuckPointerIds();
                }

                @Override
                public long uptimeMillis() {
                    return SystemClock.uptimeMillis();
                }

                @Override
                public void logWarn(String message) {
                    Ln.w(TAG + ": " + message);
                }

                @Override
                public void logInfo(String message) {
                    Ln.i(TAG + ": " + message);
                }
            }
    );

    private InputControlUtils() {
    }

    private static InputManager getManager() {
        if (manager == null) {
            manager = ServiceManager.getInputManager();
        }
        return manager;
    }

    public static String getLastInjectFailure() {
        String override = LAST_FAILURE_OVERRIDE.get();
        if (override != null) {
            return override;
        }
        InputManager current = manager;
        return current != null ? current.getLastInjectFailure() : null;
    }

    public static void resetDisplayDiagnostics(int displayId) {
        TOUCH_SESSION.resetDiagnostics(displayId);
    }

    public static TouchDiagnostics consumeDisplayDiagnostics(int displayId) {
        return TOUCH_SESSION.consumeDiagnostics(displayId);
    }

    /**
     * liftingIndex 为正在抬起的手指（压力置 0），无则传 -1；CANCEL 全部置 0
     */
    private static MotionEvent obtainEvent(List<TouchPointerSequence.Pointer> pointers,
                                           long downTimeMs,
                                           long eventTimeMs,
                                           int action,
                                           int liftingIndex,
                                           int flags) {
        boolean cancel = (action & MotionEvent.ACTION_MASK) == MotionEvent.ACTION_CANCEL;
        int n = pointers.size();
        for (int i = 0; i < n; i++) {
            TouchPointerSequence.Pointer p = pointers.get(i);
            // contact 隔离手动与自动操作；发给应用的 pointerId 独立分配并保持稳定。
            POINTER_PROPERTIES[i].id = p.getPointerId();
            MotionEvent.PointerCoords coord = POINTER_COORDS[i];
            coord.x = Math.max(0, p.getX());
            coord.y = Math.max(0, p.getY());
            coord.pressure = (cancel || i == liftingIndex) ? 0.0f : 1.0f;
            coord.size = 1.0f;
        }
        return MotionEvent.obtain(
                downTimeMs, eventTimeMs, action,
                n, POINTER_PROPERTIES, POINTER_COORDS,
                0, 0,
                1.0f, 1.0f,
                DEFAULT_DEVICE_ID, 0, DEFAULT_SOURCE, flags
        );
    }

    /**
     * reportIndex 为本次事件发生变化的手指，触控预览只上报这一根；pointers 是 event 的来源，只用于失败日志
     */
    private static TouchResult inject(MotionEvent event, List<TouchPointerSequence.Pointer> pointers,
                                      int displayId, int mode, int reportIndex) {
        LAST_FAILURE_OVERRIDE.remove();
        try {
            if (!setDisplayId(event, displayId)) {
                LAST_FAILURE_OVERRIDE.set(InputManager.FAILURE_SET_DISPLAY_ID);
                if (!isSensitiveInput()) {
                    logTouchFailure(event, pointers, reportIndex, displayId, mode, STAGE_SET_DISPLAY_ID, -1,
                            TouchResult.FAILED);
                }
                return TouchResult.FAILED;
            }
            notifyTouchCallback(event, reportIndex);
            long start = SystemClock.elapsedRealtimeNanos();
            if (getManager().injectInputEvent(event, mode)) {
                return TouchResult.DELIVERED;
            }
            long injectNanos = SystemClock.elapsedRealtimeNanos() - start;
            String failure = getLastInjectFailure();
            TouchResult result = InputManager.FAILURE_RETURNED_FALSE.equals(failure) && isDisplayPresent(displayId)
                    ? TouchResult.DROPPED
                    : TouchResult.FAILED;
            // 敏感输入期由 TouchInjectionSession 节流汇总日志，避免逐笔失败暴露解锁步数
            if (!isSensitiveInput()) {
                logTouchFailure(event, pointers, reportIndex, displayId, mode, STAGE_INJECT, injectNanos, result);
            }
            return result;
        } finally {
            event.recycle();
        }
    }

    public static void setTouchCallback(ITouchEventCallback callback) {
        touchCallback = callback;
    }

    /** 必须与 {@link #endSensitiveInput()} 成对，放在 try/finally 里 */
    public static void beginSensitiveInput() {
        SENSITIVE_DEPTH.incrementAndGet();
    }

    public static void endSensitiveInput() {
        SENSITIVE_DEPTH.decrementAndGet();
    }

    private static boolean isSensitiveInput() {
        return SENSITIVE_DEPTH.get() > 0;
    }

    /** 主屏是否还有手指按着；各屏槽位独立，主屏与虚拟屏互不影响 */
    public static boolean hasActiveContacts() {
        return hasActiveContacts(Display.DEFAULT_DISPLAY);
    }

    public static boolean hasActiveContacts(int displayId) {
        return TOUCH_SESSION.hasActiveContacts(displayId);
    }

    /** 整体 CANCEL 并清空该屏槽位；没按着时什么也不发 */
    public static void cancel(int displayId) {
        TOUCH_SESSION.cancel(displayId);
    }

    private static void notifyTouchCallback(MotionEvent event, int index) {
        ITouchEventCallback callback = touchCallback;
        if (callback == null || isSensitiveInput()) {
            return;
        }
        try {
            callback.onCallback(Math.round(event.getX(index)), Math.round(event.getY(index)),
                    event.getActionMasked(), event.getPointerId(index));
        } catch (RemoteException | RuntimeException e) {
            touchCallback = null;
            Ln.w(TAG + ": touch callback failed, clearing registration", e);
        }
    }

    @SuppressWarnings("BooleanMethodIsAlwaysInverted")
    private static boolean setDisplayId(InputEvent event, int displayId) {
        // KeyEvent 默认 INVALID_DISPLAY(-1)，不显式设置会被路由到当前焦点屏；反射不支持时主屏由 InputManager 回退放行
        return InputManager.setDisplayId(event, displayId);
    }

    private static int encodeAction(int masked, int index) {
        if (masked == TouchPointerSequence.ACTION_POINTER_DOWN
                || masked == TouchPointerSequence.ACTION_POINTER_UP) {
            return masked | (index << MotionEvent.ACTION_POINTER_INDEX_SHIFT);
        }
        return masked;
    }

    public static TouchResult down(int x, int y, int contact, int displayId) {
        return TOUCH_SESSION.apply(TouchPointerSequence.Kind.Down, x, y, contact, displayId);
    }

    public static boolean move(int x, int y, int contact, int displayId) {
        return TOUCH_SESSION.apply(TouchPointerSequence.Kind.Move, x, y, contact, displayId) == TouchResult.DELIVERED;
    }

    public static boolean up(int x, int y, int contact, int displayId) {
        return TOUCH_SESSION.apply(TouchPointerSequence.Kind.Up, x, y, contact, displayId) == TouchResult.DELIVERED;
    }

    public static boolean keyDown(int keyCode, int displayId) {
        return injectKey(KeyEvent.ACTION_DOWN, keyCode, displayId,
                InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH, "KEY_DOWN");
    }

    public static boolean keyUp(int keyCode, int displayId) {
        return injectKey(KeyEvent.ACTION_UP, keyCode, displayId,
                InputManager.INJECT_INPUT_EVENT_MODE_ASYNC, "KEY_UP");
    }

    /** 发送单次功能键（DOWN + UP）：DOWN 超时返回 false 时事件可能已送达，仍补发 UP 防卡键 */
    public static boolean sendKey(int keyCode, int displayId) {
        LAST_FAILURE_OVERRIDE.remove();
        long downTime = SystemClock.uptimeMillis();
        KeyEvent down = new KeyEvent(
                downTime, downTime, KeyEvent.ACTION_DOWN, keyCode, 0, 0,
                KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD
        );
        if (!setDisplayId(down, displayId)) {
            LAST_FAILURE_OVERRIDE.set(InputManager.FAILURE_SET_DISPLAY_ID);
            logKeyFailure(down, displayId, InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH,
                    STAGE_SET_DISPLAY_ID, -1, "SEND_KEY_DOWN");
            return false;
        }
        long startDown = SystemClock.elapsedRealtimeNanos();
        boolean downOk = getManager().injectInputEvent(down, InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH);
        if (!downOk) {
            logKeyFailure(down, displayId, InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH,
                    STAGE_INJECT, SystemClock.elapsedRealtimeNanos() - startDown, "SEND_KEY_DOWN");
        }
        long upTime = SystemClock.uptimeMillis();
        KeyEvent up = new KeyEvent(
                downTime, upTime, KeyEvent.ACTION_UP, keyCode, 0, 0,
                KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD
        );
        if (!setDisplayId(up, displayId)) {
            LAST_FAILURE_OVERRIDE.set(InputManager.FAILURE_SET_DISPLAY_ID);
            logKeyFailure(up, displayId, InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH,
                    STAGE_SET_DISPLAY_ID, -1, "SEND_KEY_UP");
            return false;
        }
        long startUp = SystemClock.elapsedRealtimeNanos();
        boolean upOk = getManager().injectInputEvent(up, InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH);
        if (!upOk) {
            logKeyFailure(up, displayId, InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH,
                    STAGE_INJECT, SystemClock.elapsedRealtimeNanos() - startUp, "SEND_KEY_UP");
        }
        return downOk && upOk;
    }

    private static boolean injectKey(int action, int keyCode, int displayId, int mode, String label) {
        LAST_FAILURE_OVERRIDE.remove();
        long now = SystemClock.uptimeMillis();
        KeyEvent keyEvent = new KeyEvent(now, now, action, keyCode, 0);

        if (!setDisplayId(keyEvent, displayId)) {
            LAST_FAILURE_OVERRIDE.set(InputManager.FAILURE_SET_DISPLAY_ID);
            logKeyFailure(keyEvent, displayId, mode, STAGE_SET_DISPLAY_ID, -1, label);
            return false;
        }
        long start = SystemClock.elapsedRealtimeNanos();
        boolean injected = getManager().injectInputEvent(keyEvent, mode);
        if (!injected) {
            logKeyFailure(keyEvent, displayId, mode, STAGE_INJECT, SystemClock.elapsedRealtimeNanos() - start, label);
        }
        return injected;
    }

    /** 最后一个事件等目标窗口处理完才返回，紧接着的点击不能抢在文字送达之前；失败日志不带键码，能拼回原文 */
    public static boolean injectTextKeys(KeyEvent[] events, int displayId) {
        LAST_FAILURE_OVERRIDE.remove();
        for (int i = 0; i < events.length; i++) {
            KeyEvent event = events[i];
            if (!setDisplayId(event, displayId)) {
                LAST_FAILURE_OVERRIDE.set(InputManager.FAILURE_SET_DISPLAY_ID);
                Ln.w(TAG + ": text key inject failed stage=" + STAGE_SET_DISPLAY_ID
                        + " index=" + i + "/" + events.length + " displayId=" + displayId);
                return false;
            }
            int mode = i == events.length - 1
                    ? InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH
                    : InputManager.INJECT_INPUT_EVENT_MODE_ASYNC;
            if (!getManager().injectInputEvent(event, mode)) {
                Ln.w(TAG + ": text key inject failed stage=" + STAGE_INJECT
                        + " index=" + i + "/" + events.length + " displayId=" + displayId
                        + " mode=" + injectModeName(mode) + displaySnapshot(displayId));
                return false;
            }
        }
        return true;
    }

    private static void logPlanFailure(TouchPointerSequence.Step step, TouchPointerSequence.Kind kind,
                                       int x, int y, int contact, int displayId,
                                       List<TouchPointerSequence.Pointer> currentSlots) {
        Ln.w(TAG + ": touch plan failed"
                + " reason=" + step.getFailureReason()
                + " kind=" + kind
                + " contact=" + contact
                + " x=" + (isSensitiveInput() ? REDACTED : String.valueOf(x))
                + " y=" + (isSensitiveInput() ? REDACTED : String.valueOf(y))
                + " displayId=" + displayId
                + " slots=" + formatPointers(currentSlots));
    }

    /**
     * injectNanos 为 injectInputEvent 本身的耗时，没走到注入传 -1
     */
    private static void logTouchFailure(MotionEvent event, List<TouchPointerSequence.Pointer> pointers,
                                        int reportIndex, int displayId, int mode, String stage,
                                        long injectNanos, TouchResult result) {
        Ln.w(TAG + ": touch inject failed"
                + " result=" + result
                + " stage=" + stage
                + " action=" + actionName(event.getActionMasked())
                + " changingIndex=" + reportIndex
                + " displayId=" + displayId
                + " eventDisplayId=" + InputManager.getDisplayIdForLog(event)
                + " mode=" + injectModeName(mode)
                + elapsedSuffix(injectNanos)
                + " pointers=" + formatPointers(pointers)
                + " slots=" + formatPointers(TOUCH_SESSION.slotsSnapshot(displayId))
                + displaySnapshot(displayId));
    }

    private static void logKeyFailure(KeyEvent event, int displayId, int mode, String stage,
                                      long injectNanos, String label) {
        if (isSensitiveInput()) {
            // 敏感输入（如解锁 PIN）节流且不记 keyCode，避免暴露数字与位数
            logKeyFailureRateLimited(displayId, label, getLastInjectFailure());
            return;
        }
        Ln.w(TAG + ": key inject failed"
                + " stage=" + stage
                + " action=" + (event.getAction() == KeyEvent.ACTION_DOWN ? "DOWN" : "UP")
                + " keyCode=" + event.getKeyCode()
                + " displayId=" + displayId
                + " eventDisplayId=" + InputManager.getDisplayIdForLog(event)
                + " mode=" + injectModeName(mode)
                + elapsedSuffix(injectNanos)
                + displaySnapshot(displayId));
    }

    private static void logKeyFailureRateLimited(int displayId, String label, String reason) {
        long now = SystemClock.uptimeMillis();
        String key = displayId + ":" + label;
        synchronized (KEY_FAILURE_LOG_TIMES) {
            Long last = KEY_FAILURE_LOG_TIMES.get(key);
            if (last != null && now - last < KEY_LOG_COOLDOWN_MS) {
                return;
            }
            KEY_FAILURE_LOG_TIMES.put(key, now);
        }
        Ln.w(TAG + ": display=" + displayId + " action=" + label + " inject failed reason="
                + (reason != null ? reason : "unknown"));
    }

    /**
     * contact 是调用方的手指编号，pointerId 是发给系统的编号，两者已解耦，都要打出来
     */
    private static String formatPointers(List<TouchPointerSequence.Pointer> pointers) {
        boolean redact = isSensitiveInput();
        StringBuilder builder = new StringBuilder("[");
        for (int i = 0; i < pointers.size(); i++) {
            TouchPointerSequence.Pointer pointer = pointers.get(i);
            if (i > 0) {
                builder.append(',');
            }
            builder.append("contact=").append(pointer.getContact())
                    .append("/pointerId=").append(pointer.getPointerId());
            if (redact) {
                builder.append('@').append(REDACTED);
            } else {
                builder.append('@').append(pointer.getX())
                        .append(',').append(pointer.getY());
            }
        }
        return builder.append(']').toString();
    }

    /** 查不到 display 列表时按不在算，宁可报失败也不把通路故障当成点击被吞 */
    private static boolean isDisplayPresent(int displayId) {
        if (displayId == 0) {
            return true;
        }
        try {
            for (int id : ServiceManager.getDisplayManager().getDisplayIds()) {
                if (id == displayId) {
                    return true;
                }
            }
        } catch (RuntimeException | AssertionError e) {
            Ln.w(TAG + ": getDisplayIds failed: " + e.getClass().getSimpleName());
        }
        return false;
    }

    /**
     * 虚拟屏被系统回收后注入必然失败，失败时记下此刻还有哪些 display；目标不在列表里就不再查详情，
     * 免得 getDisplayInfo 拿到 null 后退到 dumpsys
     */
    private static String displaySnapshot(int displayId) {
        int[] ids;
        try {
            ids = ServiceManager.getDisplayManager().getDisplayIds();
        } catch (RuntimeException | AssertionError | LinkageError e) {
            return " displays=unavailable:" + e.getClass().getSimpleName();
        }
        StringBuilder builder = new StringBuilder(" displays=[");
        boolean present = false;
        for (int i = 0; i < ids.length; i++) {
            if (i > 0) {
                builder.append(',');
            }
            builder.append(ids[i]);
            if (ids[i] == displayId) {
                builder.append('*');
                present = true;
            }
        }
        builder.append(']');
        if (!present) {
            return builder.append(" target=missing").toString();
        }
        DisplayInfo info;
        try {
            info = ServiceManager.getDisplayManager().getDisplayInfo(displayId);
        } catch (RuntimeException | AssertionError e) {
            return builder.append(" target=unavailable:").append(e.getClass().getSimpleName()).toString();
        }
        if (info == null) {
            return builder.append(" target=missing").toString();
        }
        return builder.append(" target=").append(info.size().width()).append('x').append(info.size().height())
                .append(" rotation=").append(info.rotation())
                .append(" layerStack=").append(info.layerStack())
                .append(" flags=0x").append(Integer.toHexString(info.flags()))
                .append(" dpi=").append(info.dpi())
                .append(" uniqueId=").append(info.uniqueId())
                .toString();
    }

    private static String actionName(int maskedAction) {
        switch (maskedAction) {
            case MotionEvent.ACTION_DOWN: return "DOWN";
            case MotionEvent.ACTION_UP: return "UP";
            case MotionEvent.ACTION_MOVE: return "MOVE";
            case MotionEvent.ACTION_CANCEL: return "CANCEL";
            case MotionEvent.ACTION_POINTER_DOWN: return "POINTER_DOWN";
            case MotionEvent.ACTION_POINTER_UP: return "POINTER_UP";
            default: return "UNKNOWN_" + maskedAction;
        }
    }

    private static String injectModeName(int mode) {
        switch (mode) {
            case InputManager.INJECT_INPUT_EVENT_MODE_ASYNC: return "ASYNC";
            case InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_RESULT: return "WAIT_FOR_RESULT";
            case InputManager.INJECT_INPUT_EVENT_MODE_WAIT_FOR_FINISH: return "WAIT_FOR_FINISH";
            default: return "UNKNOWN_" + mode;
        }
    }

    private static String elapsedSuffix(long nanos) {
        return nanos < 0 ? "" : String.format(Locale.US, " elapsedMs=%.1f", nanos / 1_000_000.0);
    }
}
