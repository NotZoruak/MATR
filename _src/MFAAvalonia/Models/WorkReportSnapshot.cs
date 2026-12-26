using System;
using System.Collections.Generic;

namespace MFAAvalonia.Models;

/// <summary>一个游戏日的日报快照。只保存右侧报告所需的结构化任务片段。</summary>
public sealed class WorkReportSnapshot
{
    public DateOnly GameDay { get; set; }
    public DateTime SavedAt { get; set; }
    public List<SavedWorkRecordSegment> Segments { get; set; } = [];
}
