using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>通过 BGRA 像素统计判断内番数值格的背景是否为金色。</summary>
public static class NaibanReportColorDetector
{
    public static bool IsGoldenBackground(
        ReadOnlySpan<byte> bgraPixels,
        int[] lower,
        int[] upper,
        double minimumRatio)
    {
        if (bgraPixels.Length < 4 || bgraPixels.Length % 4 != 0
            || lower.Length < 3 || upper.Length < 3)
            return false;

        var total = bgraPixels.Length / 4;
        var matched = 0;
        for (var index = 0; index < bgraPixels.Length; index += 4)
        {
            var blue = bgraPixels[index];
            var green = bgraPixels[index + 1];
            var red = bgraPixels[index + 2];
            if (red < lower[0] || red > upper[0]
                || green < lower[1] || green > upper[1]
                || blue < lower[2] || blue > upper[2])
                continue;

            // 金色具有明显的红大于绿、绿大于蓝关系，可排除白色和中性灰背景。
            if (red < green + 5 || green < blue + 15)
                continue;
            matched++;
        }

        return matched >= total * Math.Clamp(minimumRatio, 0, 1);
    }
}
