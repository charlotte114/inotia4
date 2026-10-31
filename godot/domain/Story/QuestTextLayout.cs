using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 任务正文的控制符与排版，对应原版 <c>domain/quest-text.ts</c> 与
/// <c>ui/quest-popup-layout.ts</c> 的 <c>layoutQuestText</c>：
/// 原始串用两字符色号与换行控制，先整段测量、按字断行，再恢复颜色片段——
/// 颜色标记不改变换行位置。
/// </summary>
public static class QuestTextLayout
{
    public enum Tone
    {
        Base,
        Title,
        Target,
        Person,
        Muted,
    }

    /// <summary>各语气的显示色（任务窗口的基础色为白色，见原版 <c>quest-text.ts</c> 的 draw 侧）。</summary>
    public static string ColorOf(Tone tone) => tone switch
    {
        Tone.Title => "#bf0000",
        Tone.Target => "#ff0000",
        Tone.Person => "#00b4ff",
        Tone.Muted => "#808080",
        _ => "#ffffff",
    };

    public sealed record Run(string Text, Tone Tone, float X);

    public sealed record Line(IReadOnlyList<Run> Runs, float Width);

    /// <summary>一个片段：<see cref="IsBreak"/> 为真表示断行，否则是带语气的文本。</summary>
    public readonly record struct Part(bool IsBreak, Tone Tone, string Text);

    private static readonly HashSet<char> Opening = new("（([【《「『“‘〈〔｛{".ToCharArray());

    private static readonly HashSet<char> Closing = new("，。！？；：、）)]】》」』”’〉〕｝}…,.!?;:".ToCharArray());

    /// <summary>
    /// 拆控制符：<c>$A/$R/$S/$G/$B</c> 换语气、<c>&amp;N/&amp;P/换行</c> 断行、
    /// <c>&amp;C</c> 是「灰色锁定」开关——开锁后的文字保持灰色，直到下一个 <c>&amp;C</c>（完成段用的）。
    /// </summary>
    public static List<Part> Parts(string value)
    {
        var parts = new List<Part>();
        var tone = Tone.Base;
        var locked = false;
        var lockNextColor = false;

        for (var index = 0; index < value.Length;)
        {
            // 两字符色号优先。
            if (index + 1 < value.Length && value[index] == '$' && "ABRSG".Contains(value[index + 1]))
            {
                if (!locked)
                    tone = value[index + 1] switch
                    {
                        'A' => Tone.Title,
                        'R' => Tone.Target,
                        'S' => Tone.Person,
                        'G' => Tone.Muted,
                        _ => Tone.Base,
                    };
                if (lockNextColor)
                {
                    locked = true;
                    lockNextColor = false;
                }

                index += 2;
                continue;
            }

            if (index + 1 < value.Length && value[index] == '&' && "NPC".Contains(value[index + 1]))
            {
                if (value[index + 1] == 'C')
                {
                    if (locked)
                    {
                        locked = false;
                        tone = Tone.Base;
                    }
                    else lockNextColor = true;
                }
                else parts.Add(new Part(true, tone, string.Empty)); // &N / &P：断行

                index += 2;
                continue;
            }

            if (value[index] == '\n')
            {
                parts.Add(new Part(true, tone, string.Empty));
                index += 1;
                continue;
            }

            parts.Add(new Part(false, tone, value[index].ToString()));
            index += 1;
        }

        return parts;
    }

    /// <summary>把字符流排成行：逐字加宽，超行时回退到合法断点（行尾不留起始标点、行首不落收尾标点）。</summary>
    public static List<Line> Layout(IReadOnlyList<Part> parts, float width, Func<string, float> measure)
    {
        // 段落：断行符分段；段内是逐字（字符 + 语气）。
        var paragraphs = new List<List<(char Text, Tone Tone)>> { new() };
        foreach (var part in parts)
        {
            if (part.IsBreak) paragraphs.Add([]);
            else foreach (var character in part.Text) paragraphs[^1].Add((character, part.Tone));
        }

        var lines = new List<Line>();
        foreach (var characters in paragraphs)
        {
            if (characters.Count == 0)
            {
                lines.Add(new Line([], 0f));
                continue;
            }

            var start = 0;
            while (start < characters.Count)
            {
                string Text(int end) => new(characters.Skip(start).Take(end - start).Select(c => c.Text).ToArray());
                var end = start;
                while (end < characters.Count &&
                       (end == start || measure(Text(end + 1)) <= width)) end += 1;

                if (end < characters.Count)
                {
                    // 合法断点：不能把起始标点留在行尾、也不能把收尾标点推到下一行行首。
                    var legalEnd = end;
                    while (legalEnd > start && (Opening.Contains(characters[legalEnd - 1].Text) ||
                                                 Closing.Contains(characters[legalEnd].Text)))
                        legalEnd -= 1;
                    if (legalEnd > start) end = legalEnd;
                    else while (end < characters.Count && Closing.Contains(characters[end].Text)) end += 1;
                }

                var runs = new List<Run>();
                for (var index = start; index < end; index += 1)
                {
                    var character = characters[index];
                    if (runs.Count > 0 && runs[^1].Tone == character.Tone)
                        runs[^1] = runs[^1] with { Text = runs[^1].Text + character.Text };
                    else runs.Add(new Run(character.Text.ToString(), character.Tone, measure(Text(index))));
                }

                lines.Add(new Line(runs, measure(Text(end))));
                start = end;
            }
        }

        return lines;
    }
}
