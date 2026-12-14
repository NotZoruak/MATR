global using ActionParamHelper = MFAAvalonia.Helper.ActionParamHelper;
global using IMaaImageBuffer = MaaFramework.Binding.MaaImageBuffer;

namespace MaaFramework.Binding.Buffers;

// 江户潜入使用共享的旗帜模板、色域与识别范围。匹配由 MaaFramework 执行。
internal static class PortableEdoBindings
{
    public static bool TemplateMatch(this IMaaContext context, string template, MaaImageBuffer image,
        out MaaRecognitionDetail? detail, double threshold, int x, int y, int w, int h)
    {
        detail = context.RunRecognition(new MaaNode
        {
            Recognition = "TemplateMatch", Template = template, Threshold = threshold, Roi = [x, y, w, h]
        }, image);
        return detail != null;
    }

    public static bool ColorMatch(this IMaaContext context, int ru, int gu, int bu, int rl, int gl, int bl,
        MaaImageBuffer image, out MaaRecognitionDetail? detail, double threshold, int x, int y, int w, int h, int count)
    {
        detail = context.RunRecognition(new MaaNode
        {
            Recognition = "ColorMatch", Upper = [ru, gu, bu], Lower = [rl, gl, bl],
            Count = count, Roi = [x, y, w, h]
        }, image);
        return detail != null;
    }
}
