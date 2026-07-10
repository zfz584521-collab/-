using MeetingMinutes.Core.Meetings;
using MeetingMinutes.Infrastructure.Storage;
using System.IO.Compression;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class FileMeetingSessionStoreTests
{
    [Fact]
    public void ListRecentSessions_ReturnsSessionsWithMinutesFlag()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var older = store.CreateSession("周会", DateTimeOffset.Parse("2026-07-01T10:00:00+08:00"));
            var newer = store.CreateSession("技术会", DateTimeOffset.Parse("2026-07-02T10:00:00+08:00"));
            store.SaveMinutes(newer, new MinutesDocument { Title = "技术会会议纪要", Markdown = "# 纪要" });

            var sessions = store.ListRecentSessions(10);

            Assert.Equal(newer.Id, sessions[0].Id);
            Assert.True(sessions[0].HasMinutes);
            Assert.Equal(older.Id, sessions[1].Id);
            Assert.False(sessions[1].HasMinutes);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LoadSessionAndMinutes_ReturnsSavedMeetingFiles()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("图纸会审", DateTimeOffset.Parse("2026-07-02T11:00:00+08:00"));
            store.SaveMinutes(session, new MinutesDocument { Title = "图纸会审会议纪要", Markdown = "# 图纸会审" });

            var loadedSession = store.LoadSession(session.Id);
            var loadedMinutes = store.LoadMinutes(loadedSession!);

            Assert.NotNull(loadedSession);
            Assert.Equal(session.Id, loadedSession!.Id);
            Assert.NotNull(loadedMinutes);
            Assert.Contains("图纸会审", loadedMinutes!.Markdown);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SaveMinutes_WritesMarkdownAndWordDocument()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("正式评审会", DateTimeOffset.Parse("2026-07-02T11:00:00+08:00"));
            var markdownPath = store.SaveMinutes(
                session,
                new MinutesDocument
                {
                    Title = "正式评审会会议纪要",
                    Markdown = """
                    # 正式评审会会议纪要

                    ## 决议清单

                    | 序号 | 决议事项 | 责任人 |
                    | --- | --- | --- |
                    | 1 | 完成并网方案复核 | 张三 |
                    """
                });
            var wordPath = Path.Combine(session.DirectoryPath, "minutes.docx");

            Assert.True(File.Exists(markdownPath));
            Assert.True(File.Exists(wordPath));

            var documentXml = ReadWordDocumentXml(wordPath);

            Assert.Contains("正式评审会会议纪要", documentXml);
            Assert.Contains("MeetingMinutes", documentXml);
            Assert.Contains("2026-07-02", documentXml);
            Assert.Contains("决议清单", documentXml);
            Assert.Contains("完成并网方案复核", documentXml);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SaveMinutes_WordDocumentUsesDedaoLikeDetailFormatting()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("图纸会审", DateTimeOffset.Parse("2026-07-02T11:00:00+08:00"));
            store.SaveMinutes(
                session,
                new MinutesDocument
                {
                    Title = "图纸会审会议纪要",
                    Markdown = """
                    # 图纸会审会议纪要

                    ## 📑 智能总结

                    • 录音时间：2026-07-02 11:00:00 ~ 2026-07-02 12:00:00
                    • 责任人：李工

                    ## 📅 章节概要

                    00:00:00 会议开场 本次会议介绍参会人员。

                    ## 原文

                    🟢 说话人1 [00:00:00] 请设计院先介绍图纸。
                    """
                });
            var wordPath = Path.Combine(session.DirectoryPath, "minutes.docx");

            var documentXml = ReadWordDocumentXml(wordPath);

            Assert.Contains("📑 智能总结", documentXml);
            Assert.Contains("""<w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">录音时间</w:t></w:r>""", documentXml);
            Assert.Contains("""<w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">责任人</w:t></w:r>""", documentXml);
            Assert.Contains("00:00:00", documentXml);
            Assert.Contains("""<w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">会议开场</w:t></w:r>""", documentXml);
            Assert.Contains("说话人1", documentXml);
            Assert.Contains("请设计院先介绍图纸", documentXml);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SaveMinutes_WordDocumentStripsMarkdownBoldAndIndentedListMarkers()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("行业分享", DateTimeOffset.Parse("2026-07-02T11:00:00+08:00"));
            store.SaveMinutes(
                session,
                new MinutesDocument
                {
                    Title = "行业分享会议纪要",
                    Markdown = """
                    # 行业分享会议纪要

                    ## 重点内容

                    • **受影响企业类型**:
                       - 无技改资金的北部小厂。

                    • **行业预测**: 新标准将淘汰至少 30% 的组件厂。
                    """
                });
            var wordPath = Path.Combine(session.DirectoryPath, "minutes.docx");

            var documentXml = ReadWordDocumentXml(wordPath);

            Assert.DoesNotContain("**", documentXml);
            Assert.DoesNotContain("> - 无技改资金", documentXml);
            Assert.Contains("受影响企业类型", documentXml);
            Assert.Contains("无技改资金的北部小厂", documentXml);
            Assert.Contains("行业预测", documentXml);
            Assert.Contains("""<w:r><w:t>• </w:t></w:r>""", documentXml);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ListRecentSessions_ReturnsDeliveryFailureReason()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("复盘会", DateTimeOffset.Parse("2026-07-02T15:00:00+08:00"));
            File.WriteAllText(
                Path.Combine(session.DirectoryPath, "delivery.json"),
                """
                [
                  {
                    "TargetName": "钉钉群",
                    "Type": "dingtalk",
                    "Success": false,
                    "PartIndex": 1,
                    "PartCount": 1,
                    "Error": "keywords not match",
                    "SentAt": "2026-07-02T15:30:00+08:00"
                  }
                ]
                """);

            var summary = store.ListRecentSessions(10).Single();

            Assert.Equal(MeetingDeliveryStatus.Failed, summary.DeliveryStatus);
            Assert.Contains("钉钉群", summary.DeliveryFailureReason);
            Assert.Contains("keywords not match", summary.DeliveryFailureReason);
            Assert.Contains("发送失败", summary.DisplayText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ListRecentSessions_ReturnsAudioFileHealth()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var normal = store.CreateSession("正常音频", DateTimeOffset.Parse("2026-07-02T15:00:00+08:00"));
            var normalAudio = Path.Combine(normal.DirectoryPath, "audio", "system.wav");
            File.WriteAllBytes(normalAudio, new byte[2048]);
            normal.AudioFiles.Add(normalAudio);
            store.SaveMetadata(normal);

            var silent = store.CreateSession("空音频", DateTimeOffset.Parse("2026-07-02T16:00:00+08:00"));
            var silentAudio = Path.Combine(silent.DirectoryPath, "audio", "system.wav");
            File.WriteAllBytes(silentAudio, new byte[44]);
            silent.AudioFiles.Add(silentAudio);
            store.SaveMetadata(silent);

            var missing = store.CreateSession("缺失音频", DateTimeOffset.Parse("2026-07-02T17:00:00+08:00"));
            missing.AudioFiles.Add(Path.Combine(missing.DirectoryPath, "audio", "missing.wav"));
            store.SaveMetadata(missing);

            var summaries = store.ListRecentSessions(10).ToDictionary(item => item.Title);

            Assert.Equal(MeetingAudioStatus.Available, summaries["正常音频-20260702-1500"].AudioStatus);
            Assert.Equal(MeetingAudioStatus.PossiblySilent, summaries["空音频-20260702-1600"].AudioStatus);
            Assert.Equal(MeetingAudioStatus.Missing, summaries["缺失音频-20260702-1700"].AudioStatus);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LoadDetails_ReturnsAudioAndDeliveryRecords()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("detail-meeting", DateTimeOffset.Parse("2026-07-02T18:00:00+08:00"));
            var normalAudio = Path.Combine(session.DirectoryPath, "audio", "system.wav");
            File.WriteAllBytes(normalAudio, new byte[4096]);
            session.AudioFiles.Add(normalAudio);
            session.AudioFiles.Add(Path.Combine(session.DirectoryPath, "audio", "missing.wav"));
            store.SaveMetadata(session);
            File.WriteAllText(
                Path.Combine(session.DirectoryPath, "delivery.json"),
                """
                [
                  {
                    "TargetName": "ops",
                    "Type": "dingtalk",
                    "Success": true,
                    "PartIndex": 1,
                    "PartCount": 2,
                    "Error": null,
                    "SentAt": "2026-07-02T18:30:00+08:00"
                  },
                  {
                    "TargetName": "ops",
                    "Type": "dingtalk",
                    "Success": false,
                    "PartIndex": 2,
                    "PartCount": 2,
                    "Error": "keywords not match",
                    "SentAt": "2026-07-02T18:31:00+08:00"
                  }
                ]
                """);

            var details = store.LoadDetails(session.Id);

            Assert.NotNull(details);
            Assert.Equal(2, details!.AudioFiles.Count);
            Assert.Contains(details.AudioFiles, item =>
                item.FileName == "system.wav" && item.Status == MeetingAudioFileStatus.Available);
            Assert.Contains(details.AudioFiles, item =>
                item.FileName == "missing.wav" && item.Status == MeetingAudioFileStatus.Missing);
            Assert.Equal(2, details.DeliveryRecords.Count);
            Assert.Contains(details.DeliveryRecords, item =>
                item.TargetName == "ops" &&
                item.Success &&
                item.PartIndex == 1 &&
                item.PartCount == 2);
            Assert.Contains(details.DeliveryRecords, item =>
                item.TargetName == "ops" &&
                !item.Success &&
                item.Error == "keywords not match");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ListRecentSessions_UsesLatestDeliveryAttemptStatus()
    {
        var root = CreateTempDirectory();
        var store = new FileMeetingSessionStore(root);

        try
        {
            var session = store.CreateSession("delivery-history", DateTimeOffset.Parse("2026-07-02T19:00:00+08:00"));
            store.SaveMinutes(session, new MinutesDocument { Title = "delivery-history", Markdown = "# Minutes" });
            File.WriteAllText(
                Path.Combine(session.DirectoryPath, "delivery.json"),
                """
                [
                  {
                    "AttemptId": "20260702-190000",
                    "TargetName": "ops",
                    "Type": "dingtalk",
                    "Success": false,
                    "PartIndex": 1,
                    "PartCount": 1,
                    "Error": "keywords not match",
                    "SentAt": "2026-07-02T19:00:00+08:00"
                  },
                  {
                    "AttemptId": "20260702-191000",
                    "TargetName": "ops",
                    "Type": "dingtalk",
                    "Success": true,
                    "PartIndex": 1,
                    "PartCount": 1,
                    "Error": null,
                    "SentAt": "2026-07-02T19:10:00+08:00"
                  }
                ]
                """);

            var summary = store.ListRecentSessions(10).Single();
            var details = store.LoadDetails(session.Id);

            Assert.Equal(MeetingDeliveryStatus.Succeeded, summary.DeliveryStatus);
            Assert.Null(summary.DeliveryFailureReason);
            Assert.NotNull(details);
            Assert.Equal(2, details!.DeliveryRecords.Count);
            Assert.Contains(details.DeliveryRecords, item =>
                item.AttemptId == "20260702-190000" && !item.IsLatestAttempt);
            Assert.Contains(details.DeliveryRecords, item =>
                item.AttemptId == "20260702-191000" && item.IsLatestAttempt);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"meeting-minutes-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ReadWordDocumentXml(string wordPath)
    {
        using var archive = ZipFile.OpenRead(wordPath);
        Assert.NotNull(archive.GetEntry("word/document.xml"));
        using var documentStream = archive.GetEntry("word/document.xml")!.Open();
        using var reader = new StreamReader(documentStream);
        return reader.ReadToEnd();
    }
}
