using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW.Custom;

internal static unsafe partial class Program
{
    private static bool RegisterNewMixExecutionActions() =>
        MaaAgentServerRegisterCustomAction("FlowerBrushSwordSelectionAction", &ExecuteFlowerSelection, 0) != 0 &&
        MaaAgentServerRegisterCustomAction("ClickTopRepairableSwordAction", &ExecuteRepairSelection, 0) != 0 &&
        MaaAgentServerRegisterCustomAction("RepairCooldownCheckAction", &ExecuteRepairCooldown, 0) != 0 &&
        MaaAgentServerRegisterCustomAction("NewMixTargetSelectionAction", &ExecuteNewMixTarget, 0) != 0 &&
        MaaAgentServerRegisterCustomAction("MixGreedySelectionAction", &ExecuteNewMixMaterials, 0) != 0 &&
        LogisticsRegisterRecognition("NewMixTargetSelectionRecognition", &RecognizeNewMixTarget, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte ExecuteFlowerSelection(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        ExecuteDesktopAction(new FlowerBrushSwordSelectionAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte ExecuteRepairSelection(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        ExecuteDesktopAction(new ClickTopRepairableSwordAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte ExecuteRepairCooldown(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        ExecuteDesktopAction(new RepairCooldownCheckAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte ExecuteNewMixTarget(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        NewMixTargetSelectionState.Current = new(NewMixTargetSelectionOutcome.Unreadable, 0);
        return ExecuteDesktopAction(new NewMixTargetSelectionAction(), context, parameters);
    }

    [UnmanagedCallersOnly]
    private static byte ExecuteNewMixMaterials(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        ExecuteDesktopAction(new MixGreedySelectionAction(), context, parameters);

    private static byte ExecuteDesktopAction(IMaaCustomAction action, nint context, nint parameters)
    {
        try
        {
            var binding = new AndroidMixContext(context);
            var args = new RunArgs(Marshal.PtrToStringUTF8(parameters) ?? "{}");
            var results = new RunResults();
            return action.Run(binding, args, results) ? (byte)1 : (byte)0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓动作] {action.Name}执行失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte RecognizeNewMixTarget(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            using var json = ReadJson(parameters);
            if (MaaTaskerStopping(MaaContextGetTasker(context)) != 0 ||
                !json.RootElement.TryGetProperty("outcome", out var outcome) ||
                !Enum.TryParse<NewMixTargetSelectionOutcome>(outcome.GetString(), out var expected) ||
                NewMixTargetSelectionState.Current.Outcome != expected)
                return 0;
            if (roi != null && outBox != null) *outBox = *roi;
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓习合] 目标结果识别失败：{error.Message}");
            return 0;
        }
    }

    internal sealed class AndroidMixContext(nint context, nint recognitionImage = 0) : IMaaContext, MFAAvalonia.Extensions.MaaFW.IPortableActivityContext
    {
        public MFAAvalonia.Extensions.MaaFW.PortableActivityTask ActivityTask => ReadAndroidActivityTask(context);
        public nint TaskerId => _tasker;
        public bool OverridePipeline(string patch) => LogisticsOverridePipeline(context, patch) != 0;
        public IReadOnlyCollection<string> AllowedSwords()
        {
            using var runtime = new DisassembleRuntime(context);
            return runtime.ReadAllowedNames();
        }
        public void AddLog(string message) => LogisticsGuiLog(context, message);
        private readonly nint _tasker = MaaContextGetTasker(context);

        // MaaFW 的远程任务器每次获取控制器都会替换并释放旧对象，原生调用前必须重新获取。
        private nint AcquireController()
            => _tasker == 0 ? 0 : MaaTaskerGetController(_tasker);

        private nint RequireController()
        {
            var controller = AcquireController();
            if (controller == 0)
                throw new InvalidOperationException("MaaFW 控制器不可用。");
            return controller;
        }

        public void ThrowIfStopping()
        {
            if (_tasker == 0 || MaaTaskerStopping(_tasker) != 0)
                throw new MaaStopException();
        }

        public MaaImageBuffer? GetImage()
        {
            ThrowIfStopping();
            if (recognitionImage != 0)
            {
                var channels = MaaImageBufferType(recognitionImage) switch { 16 => 3, 24 => 4, _ => 0 };
                var pixels = MaaImageBufferGetRawData(recognitionImage);
                if (channels == 0 || pixels == 0) return null;
                return new MaaImageBuffer(recognitionImage,
                    new(MaaImageBufferWidth(recognitionImage), MaaImageBufferHeight(recognitionImage), channels, pixels), () => { });
            }
            var controller = AcquireController();
            if (controller == 0) return null;
            var image = MaaImageBufferCreate();
            if (image == 0) return null;
            try
            {
                WaitInput(controller, MaaControllerPostScreencap(controller));
                if (MaaControllerCachedImage(controller, image) == 0 ||
                    MaaImageBufferWidth(image) != 1280 || MaaImageBufferHeight(image) != 720)
                    throw new InvalidOperationException("习合需要 1280×720 的游戏截图。");
                var channels = MaaImageBufferType(image) switch { 16 => 3, 24 => 4, _ => 0 };
                var pixels = MaaImageBufferGetRawData(image);
                if (channels == 0 || pixels == 0)
                    throw new InvalidOperationException("习合截图像素格式不受支持。");
                return new MaaImageBuffer(image, new(1280, 720, channels, pixels), () => MaaImageBufferDestroy(image));
            }
            catch
            {
                MaaImageBufferDestroy(image);
                throw;
            }
        }

        public MaaRecognitionDetail? RunRecognition(MaaNode node, MaaImageBuffer image)
        {
            ThrowIfStopping();
            var roi = new JsonArray();
            foreach (var value in node.Roi) ((ICollection<JsonNode?>)roi).Add(JsonValue.Create(value));
            var parameters = new JsonObject { ["roi"] = roi };
            if (node.Template != null)
            {
                parameters["template"] = node.Template;
                parameters["threshold"] = node.Threshold;
                parameters["green_mask"] = node.GreenMask;
            }
            else if (node.Upper != null && node.Lower != null)
            {
                parameters["upper"] = new JsonArray(node.Upper[0], node.Upper[1], node.Upper[2]);
                parameters["lower"] = new JsonArray(node.Lower[0], node.Lower[1], node.Lower[2]);
                parameters["count"] = node.Count;
            }
            else parameters["only_rec"] = node.OnlyRec;
            if (node.Expected.Count > 0)
            {
                var expected = new JsonArray();
                foreach (var text in node.Expected) ((ICollection<JsonNode?>)expected).Add(MatrCreateJsonStringNode(text));
                parameters["expected"] = expected;
            }
            var id = MaaContextRunRecognitionDirect(context, node.Recognition, MatrSerializeJsonNode(parameters), image.NativeHandle);
            var detail = MaaStringBufferCreate();
            try
            {
                byte hit = 0;
                if (detail == 0 || id <= 0 || MaaTaskerGetRecognitionDetail(_tasker, id, 0, 0, &hit, null, detail, 0, 0) == 0 || hit == 0)
                    return null;
                return new(Marshal.PtrToStringUTF8(MaaStringBufferGet(detail)) ?? "{}");
            }
            finally { if (detail != 0) MaaStringBufferDestroy(detail); }
        }

        public string GetText(int x, int y, int width, int height, MaaImageBuffer image)
        {
            var result = RunRecognition(new MaaNode { Roi = [x, y, width, height] }, image);
            if (result == null) return "";
            // 与桌面 GetText 一致，只读取最佳文本，避免把多个数字拼成虚假的累计 PT。
            return ReadCallbackBestText(result.Detail);
        }

        internal NaibanReportOcrReading ReadNaibanReportText(int[] roi, MaaImageBuffer image)
        {
            ThrowIfStopping();
            var id = MaaContextRunRecognitionDirect(
                context,
                "OCR",
                $$"""{"roi":[{{roi[0]}},{{roi[1]}},{{roi[2]}},{{roi[3]}}],"only_rec":true}""",
                image.NativeHandle);
            if (id <= 0)
                return NaibanReportOcrReading.Failed();

            var detail = MaaStringBufferCreate();
            if (detail == 0)
                return NaibanReportOcrReading.Failed();
            try
            {
                byte hit = 0;
                var success = MaaTaskerGetRecognitionDetail(
                    _tasker,
                    id,
                    0,
                    0,
                    &hit,
                    null,
                    detail,
                    0,
                    0);
                if (success == 0)
                    return NaibanReportOcrReading.Failed();
                return ReadNaibanReportOcrDetail(
                    Marshal.PtrToStringUTF8(MaaStringBufferGet(detail)) ?? "{}",
                    hit != 0);
            }
            finally
            {
                MaaStringBufferDestroy(detail);
            }
        }

        // 所有输入等待控制器成功事件，活动记录随 MaaFW 控制器事件送回外壳。
        public void ClickWithProgress(int x, int y)
        {
            ThrowIfStopping();
            var controller = RequireController();
            WaitInput(controller, LogisticsPostClick(controller, x, y));
        }
        public void TouchDownWithProgress(int contact, int x, int y, int pressure)
        {
            ThrowIfStopping();
            var controller = RequireController();
            WaitInput(controller, MaaControllerPostTouchDown(controller, contact, x, y, pressure));
        }
        public void TouchMoveWithProgress(int contact, int x, int y, int pressure)
        {
            ThrowIfStopping();
            var controller = RequireController();
            WaitInput(controller, MaaControllerPostTouchMove(controller, contact, x, y, pressure));
        }
        public void TouchUpWithProgress(int contact)
        {
            // 停止时仍尝试抬手，避免遗留按下状态。
            var controller = RequireController();
            var id = MaaControllerPostTouchUp(controller, contact);
            var status = id > 0 ? MaaControllerWait(controller, id) : 0;
            ThrowIfStopping();
            if (status != MaaStatusSucceeded)
                throw new InvalidOperationException("习合抬手未成功。");
        }
        private void WaitInput(nint controller, long id)
        {
            if (id <= 0 || MaaControllerWait(controller, id) != MaaStatusSucceeded)
                throw new InvalidOperationException("习合截图或输入未成功。");
            ThrowIfStopping();
        }
    }
}
