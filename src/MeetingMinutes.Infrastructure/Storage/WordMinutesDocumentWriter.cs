using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.Storage;

internal static partial class WordMinutesDocumentWriter
{
    private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string RelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    // 页面内容区宽度 = A4 宽度 11906 - 左右页边距各 1440 = 9026 twips
    private const int PageContentWidth = 9026;
    private const int TableRowMinHeight = 400; // 最小行高约 20pt
    private const string DocumentSourceName = "MeetingMinutes";

    public static void Write(string path, MeetingSession session, MinutesDocument minutes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteEntry(archive, "[Content_Types].xml", BuildContentTypes());
        WriteEntry(archive, "_rels/.rels", BuildPackageRelationships());
        WriteEntry(archive, "word/_rels/document.xml.rels", BuildDocumentRelationships());
        WriteEntry(archive, "word/styles.xml", BuildStyles());
        WriteEntry(archive, "docProps/core.xml", BuildCoreProperties(minutes));
        WriteEntry(archive, "docProps/app.xml", BuildAppProperties());
        WriteEntry(archive, "word/document.xml", BuildDocument(session, minutes));
    }

    private static string BuildDocument(MeetingSession session, MinutesDocument minutes)
    {
        var body = new StringBuilder();
        body.Append(BuildDocumentHeader(session, minutes));
        body.Append(BuildMarkdownBody(RemoveLeadingTitle(minutes.Markdown)));
        body.Append(BuildSectionProperties());

        return $$"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="{{WordNamespace}}" xmlns:r="{{RelationshipNamespace}}">
              <w:body>
            {{body}}
              </w:body>
            </w:document>
            """;
    }

    private static string BuildDocumentHeader(MeetingSession session, MinutesDocument minutes)
    {
        var title = string.IsNullOrWhiteSpace(minutes.Title) ? "会议纪要" : minutes.Title.Trim();
        return $$"""
            <w:p>
              <w:pPr><w:pStyle w:val="Title"/></w:pPr>
              <w:r><w:t>{{Escape(title)}}</w:t></w:r>
            </w:p>
            {{BuildHeaderMetadataLine(DocumentSourceName)}}
            {{BuildHeaderMetadataLine(session.StartedAt.ToString("yyyy-MM-dd"), afterSpacing: 300)}}
            """;
    }

    private static string BuildHeaderMetadataLine(string text, int afterSpacing = 40) =>
        $$"""
            <w:p>
              <w:pPr><w:pStyle w:val="HeaderMeta"/><w:spacing w:after="{{afterSpacing}}" w:line="276" w:lineRule="auto"/></w:pPr>
              <w:r><w:t>{{Escape(text)}}</w:t></w:r>
            </w:p>
            """;

    private static string BuildMarkdownBody(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var builder = new StringBuilder();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (TryReadMarkdownTable(lines, ref i, out var tableXml))
            {
                builder.AppendLine(tableXml);
                builder.AppendLine(BuildParagraph(""));
                continue;
            }

            var headingMatch = HeadingRegex().Match(line);
            if (headingMatch.Success)
            {
                var level = Math.Min(3, headingMatch.Groups[1].Value.Length);
                builder.AppendLine(BuildHeading(headingMatch.Groups[2].Value.Trim(), level));
                continue;
            }

            var bulletMatch = BulletRegex().Match(line);
            if (bulletMatch.Success)
            {
                builder.AppendLine(BuildBullet(bulletMatch.Groups[1].Value.Trim()));
                continue;
            }

            var timelineMatch = TimelineSummaryRegex().Match(line);
            if (timelineMatch.Success)
            {
                builder.AppendLine(BuildTimelineSummary(
                    timelineMatch.Groups[1].Value,
                    timelineMatch.Groups[2].Value.Trim(),
                    timelineMatch.Groups[3].Value.Trim()));
                continue;
            }

            builder.AppendLine(BuildParagraph(line.Trim()));
        }

        return builder.ToString();
    }

    private static bool TryReadMarkdownTable(string[] lines, ref int index, out string tableXml)
    {
        tableXml = "";
        if (index + 1 >= lines.Length ||
            !IsMarkdownTableRow(lines[index]) ||
            !IsMarkdownTableSeparator(lines[index + 1]))
        {
            return false;
        }

        var rows = new List<string[]>
        {
            SplitMarkdownTableRow(lines[index])
        };

        index += 2;
        while (index < lines.Length && IsMarkdownTableRow(lines[index]))
        {
            rows.Add(SplitMarkdownTableRow(lines[index]));
            index++;
        }

        index--;
        tableXml = BuildTable(rows);
        return true;
    }

    private static string BuildTable(IReadOnlyList<string[]> rows)
    {
        var columnCount = rows.Count > 0 ? rows[0].Length : 1;
        var columnWidth = PageContentWidth / columnCount;

        var builder = new StringBuilder();
        builder.AppendLine("<w:tbl>");
        builder.AppendLine(BuildTableProperties());
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            builder.AppendLine("<w:tr>");
            builder.AppendLine(BuildTableRowProperties());
            foreach (var cell in rows[rowIndex])
            {
                builder.AppendLine(BuildCell(cell, shade: rowIndex == 0, width: columnWidth));
            }

            builder.AppendLine("</w:tr>");
        }

        builder.AppendLine("</w:tbl>");
        return builder.ToString();
    }

    private static string BuildTableProperties() =>
        $"""
            <w:tblPr>
              <w:tblW w:w="{PageContentWidth}" w:type="dxa"/>
              <w:tblBorders>
                <w:top w:val="single" w:sz="6" w:space="0" w:color="666666"/>
                <w:left w:val="single" w:sz="6" w:space="0" w:color="666666"/>
                <w:bottom w:val="single" w:sz="6" w:space="0" w:color="666666"/>
                <w:right w:val="single" w:sz="6" w:space="0" w:color="666666"/>
                <w:insideH w:val="single" w:sz="4" w:space="0" w:color="999999"/>
                <w:insideV w:val="single" w:sz="4" w:space="0" w:color="999999"/>
              </w:tblBorders>
              <w:tblCellMar>
                <w:top w:w="80" w:type="dxa"/>
                <w:left w:w="100" w:type="dxa"/>
                <w:bottom w:w="80" w:type="dxa"/>
                <w:right w:w="100" w:type="dxa"/>
              </w:tblCellMar>
            </w:tblPr>
        """;

    private static string BuildTableRowProperties() =>
        $"""
              <w:trPr><w:trHeight w:val="{TableRowMinHeight}" w:hRule="atLeast"/></w:trPr>
        """;

    private static string BuildCell(string text, bool shade = false, int? width = null)
    {
        var widthXml = width is null ? "" : $"""<w:tcW w:w="{width}" w:type="dxa"/>""";
        var shadeXml = shade ? """<w:shd w:fill="EDEDED"/>""" : "";
        return $$"""
            <w:tc>
              <w:tcPr>{{widthXml}}{{shadeXml}}<w:vAlign w:val="center"/></w:tcPr>
              {{BuildParagraph(text, bold: shade, inTable: true)}}
            </w:tc>
            """;
    }

    private static string BuildHeading(string text, int level)
    {
        var style = level switch
        {
            1 => "Heading1",
            2 => "Heading2",
            _ => "Heading3"
        };

        var prefix = level switch
        {
            1 => "",
            2 => "",
            _ => ""
        };

        return $$"""
            <w:p>
              <w:pPr><w:pStyle w:val="{{style}}"/></w:pPr>
              <w:r><w:t>{{Escape(prefix + text)}}</w:t></w:r>
            </w:p>
            """;
    }

    private static string BuildBullet(string text) =>
        $$"""
            <w:p>
              <w:pPr><w:spacing w:after="80" w:line="276" w:lineRule="auto"/><w:ind w:left="420" w:hanging="220"/></w:pPr>
              <w:r><w:t>• </w:t></w:r>{{BuildLabelRuns(text)}}
            </w:p>
            """;

    private static string BuildTimelineSummary(string timestamp, string title, string summary) =>
        $$"""
            <w:p>
              <w:pPr><w:spacing w:after="80" w:line="276" w:lineRule="auto"/></w:pPr>
              <w:r><w:t xml:space="preserve">{{Escape(timestamp)}} </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">{{Escape(title)}}</w:t></w:r><w:r><w:t xml:space="preserve">{{Escape(string.IsNullOrWhiteSpace(summary) ? "" : " " + summary)}}</w:t></w:r>
            </w:p>
            """;

    private static string BuildParagraph(string text, bool bold = false, bool inTable = false)
    {
        var afterSpacing = inTable ? "40" : "80";
        var fontSize = inTable ? """<w:sz w:val="20"/>""" : "";
        var runs = bold
            ? $"""<w:r><w:rPr><w:b/>{fontSize}</w:rPr><w:t xml:space="preserve">{Escape(text)}</w:t></w:r>"""
            : BuildRuns(text, fontSize);
        return $$"""
            <w:p>
              <w:pPr><w:spacing w:after="{{afterSpacing}}" w:line="276" w:lineRule="auto"/></w:pPr>
              {{runs}}
            </w:p>
            """;
    }

    private static string BuildLabelRuns(string text)
    {
        var match = BulletLabelRegex().Match(text);
        if (!match.Success)
        {
            return BuildRuns(text);
        }

        var label = StripInlineBoldMarkers(match.Groups[1].Value);
        return
            $"""<w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">{Escape(label)}</w:t></w:r>""" +
            BuildRuns(match.Groups[2].Value + match.Groups[3].Value);
    }

    /// <summary>
    /// 解析行内 markdown 加粗语法（**text**），生成对应的 OOXML runs。
    /// </summary>
    private static string BuildRuns(string text, string extraRunProperties = "")
    {
        var segments = SplitInlineBold(text);
        if (segments.Count == 0)
        {
            return $"""<w:r><w:rPr>{extraRunProperties}</w:rPr><w:t xml:space="preserve">{Escape(text)}</w:t></w:r>""";
        }

        var builder = new StringBuilder();
        foreach (var (content, isBold) in segments)
        {
            if (string.IsNullOrEmpty(content)) continue;
            var boldXml = isBold ? "<w:b/>" : "";
            builder.Append($"""<w:r><w:rPr>{boldXml}{extraRunProperties}</w:rPr><w:t xml:space="preserve">{Escape(content)}</w:t></w:r>""");
        }
        return builder.ToString();
    }

    /// <summary>
    /// 将文本按 **bold** 标记拆分为 (内容, 是否加粗) 的片段列表。
    /// </summary>
    private static List<(string Text, bool IsBold)> SplitInlineBold(string text)
    {
        var result = new List<(string Text, bool IsBold)>();
        var parts = text.Split(["**"], StringSplitOptions.None);
        for (var i = 0; i < parts.Length; i++)
        {
            if (string.IsNullOrEmpty(parts[i])) continue;
            result.Add((parts[i], i % 2 == 1));
        }
        return result;
    }

    private static string StripInlineBoldMarkers(string text) =>
        text.Replace("**", "", StringComparison.Ordinal);

    private static string BuildSectionProperties() =>
        """
            <w:sectPr>
              <w:pgSz w:w="11906" w:h="16838"/>
              <w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/>
              <w:cols w:space="425"/>
              <w:docGrid w:type="lines" w:linePitch="276"/>
            </w:sectPr>
        """;

    private static string RemoveLeadingTitle(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
        {
            lines.RemoveAt(0);
        }

        if (lines.Count > 0 && lines[0].TrimStart().StartsWith("# ", StringComparison.Ordinal))
        {
            lines.RemoveAt(0);
        }

        return string.Join('\n', lines);
    }

    private static bool IsMarkdownTableRow(string line) =>
        line.Trim().StartsWith('|') && line.Trim().EndsWith('|');

    private static bool IsMarkdownTableSeparator(string line)
    {
        var trimmed = line.Trim();
        return IsMarkdownTableRow(trimmed) &&
               trimmed.Trim('|', ' ')
                   .Split('|')
                   .All(item => item.Trim().All(ch => ch is '-' or ':' or ' '));
    }

    private static string[] SplitMarkdownTableRow(string line) =>
        line.Trim().Trim('|').Split('|').Select(item => item.Trim()).ToArray();

    private static string BuildContentTypes() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
          <Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/>
          <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>
          <Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>
        </Types>
        """;

    private static string BuildPackageRelationships() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
          <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/>
        </Relationships>
        """;

    private static string BuildDocumentRelationships() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    private static string BuildStyles() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
          <w:docDefaults>
            <w:rPrDefault>
              <w:rPr>
                <w:rFonts w:ascii="Microsoft YaHei" w:eastAsia="SimSun" w:hAnsi="Microsoft YaHei"/>
                <w:sz w:val="21"/>
              </w:rPr>
            </w:rPrDefault>
          </w:docDefaults>
          <w:style w:type="paragraph" w:styleId="Title">
            <w:name w:val="Title"/>
            <w:pPr><w:spacing w:after="120" w:line="276" w:lineRule="auto"/></w:pPr>
            <w:rPr><w:b/><w:sz w:val="56"/><w:rFonts w:ascii="Times New Roman" w:eastAsia="SimHei" w:hAnsi="Times New Roman"/></w:rPr>
          </w:style>
          <w:style w:type="paragraph" w:styleId="HeaderMeta">
            <w:name w:val="Header Meta"/>
            <w:pPr><w:spacing w:after="40" w:line="276" w:lineRule="auto"/></w:pPr>
            <w:rPr><w:sz w:val="24"/><w:rFonts w:ascii="Times New Roman" w:eastAsia="SimSun" w:hAnsi="Times New Roman"/></w:rPr>
          </w:style>
          <w:style w:type="paragraph" w:styleId="Heading1">
            <w:name w:val="heading 1"/>
            <w:pPr><w:spacing w:before="260" w:after="120" w:line="276" w:lineRule="auto"/></w:pPr>
            <w:rPr><w:b/><w:sz w:val="28"/><w:rFonts w:ascii="Times New Roman" w:eastAsia="SimHei" w:hAnsi="Times New Roman"/></w:rPr>
          </w:style>
          <w:style w:type="paragraph" w:styleId="Heading2">
            <w:name w:val="heading 2"/>
            <w:pPr><w:spacing w:before="180" w:after="80" w:line="276" w:lineRule="auto"/></w:pPr>
            <w:rPr><w:b/><w:sz w:val="24"/><w:rFonts w:ascii="Times New Roman" w:eastAsia="SimHei" w:hAnsi="Times New Roman"/></w:rPr>
          </w:style>
          <w:style w:type="paragraph" w:styleId="Heading3">
            <w:name w:val="heading 3"/>
            <w:pPr><w:spacing w:before="140" w:after="60" w:line="276" w:lineRule="auto"/></w:pPr>
            <w:rPr><w:b/><w:sz w:val="22"/><w:rFonts w:ascii="Times New Roman" w:eastAsia="SimHei" w:hAnsi="Times New Roman"/></w:rPr>
          </w:style>
        </w:styles>
        """;

    private static string BuildCoreProperties(MinutesDocument minutes) =>
        $$"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties"
                           xmlns:dc="http://purl.org/dc/elements/1.1/"
                           xmlns:dcterms="http://purl.org/dc/terms/"
                           xmlns:dcmitype="http://purl.org/dc/dcmitype/"
                           xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <dc:title>{{Escape(minutes.Title)}}</dc:title>
          <dc:creator>MeetingMinutes</dc:creator>
          <cp:lastModifiedBy>MeetingMinutes</cp:lastModifiedBy>
          <dcterms:created xsi:type="dcterms:W3CDTF">{{minutes.GeneratedAt.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}</dcterms:created>
          <dcterms:modified xsi:type="dcterms:W3CDTF">{{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}}</dcterms:modified>
        </cp:coreProperties>
        """;

    private static string BuildAppProperties() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"
                    xmlns:vt="http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes">
          <Application>MeetingMinutes</Application>
          <DocSecurity>0</DocSecurity>
          <ScaleCrop>false</ScaleCrop>
        </Properties>
        """;

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string Escape(string value) => SecurityElement.Escape(value) ?? "";

    [GeneratedRegex("^(#{1,6})\\s+(.+)$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex("^\\s*[•\\-*+]\\s+(.+)$")]
    private static partial Regex BulletRegex();

    [GeneratedRegex("^([^：:]{1,24})([：:])(.*)$")]
    private static partial Regex BulletLabelRegex();

    [GeneratedRegex("^(\\d{2}:\\d{2}:\\d{2})\\s+([^\\s].*?)(?:\\s+(.+))?$")]
    private static partial Regex TimelineSummaryRegex();
}
