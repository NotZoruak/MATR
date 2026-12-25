package com.aliothmoon.maafw;

/**
 * 特权进程回投执行事件；app 侧 MaaFrameworkRunnerPort 转成 RunnerEvent / RunnerState
 * 全部 oneway：native 回调线程不能被 app 侧阻塞
 */
oneway interface IMaaRunnerCallback {

    /** MaaFramework 的原始通知（MaaMsg.h 的 message + details_json） */
    void onEvent(String message, String detailsJson) = 1;

    void onTaskStarted(String taskName, int index, int total) = 2;

    /**
     * cancelled：没成功是因为外壳叫停了这一轮，不是任务自己失败
     * 放在末尾：新旧两端对不上时缺的那个读成 false，照旧按失败收
     */
    void onTaskFinished(String taskName, boolean success, String message, boolean cancelled) = 3;

    /** outcome 取 RunOutcome 的取值；reason 仅在整轮失败时非空，AGENT_LAUNCH_FAILED 时是失败 agent 的序号 */
    void onFinished(int outcome, String reason) = 4;

    void onAgentOutput(String line, boolean fromStderr) = 5;

    /** 一个 agent child 已 connect（含本轮复用已在线的）；[exec] 是真正拉起的可执行体，不是 PI 的 child_exec */
    void onAgentConnected(int index, int total, String exec) = 6;

    /**
     * 一个 agent child 没被要求退出却退了；exitCode 被信号杀死时为 128 + 信号号，
     * crashReport 是 log/crash/ 下的现场文件名，没捞到为 null
     */
    void onAgentExited(int index, String exec, int exitCode, String crashReport) = 7;

    /** 同一时间只等一个页面。只传项目参数，脚本和提交正文不经过 Binder。
     * deadlineMs 是 Android 两进程按 System.nanoTime() 换算为毫秒的单调时钟截止值，不是 Unix 时间。 */
    void onWebViewRequested(long id, String url, String script, String output, long deadlineMs) = 8;

    void onWebViewClosed(long id) = 9;
}
