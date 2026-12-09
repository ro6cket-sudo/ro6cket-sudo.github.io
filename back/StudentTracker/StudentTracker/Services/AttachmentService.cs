using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public sealed record AttachmentOwner(
    Guid? TicketId = null,
    Guid? CommentId = null,
    Guid? SubmissionId = null,
    Guid? ReviewDecisionId = null
);

public interface IAttachmentStorage
{
    void Save(Attachment attachment, byte[] bytes);
    Task<byte[]> Read(Guid id, CancellationToken ct);
}

public sealed class PostgresAttachmentStorage(TrackerDb db) : IAttachmentStorage
{
    public void Save(Attachment attachment, byte[] bytes) =>
        attachment.Content = new AttachmentContent { Id = attachment.Id, Bytes = bytes };

    public async Task<byte[]> Read(Guid id, CancellationToken ct) =>
        await db.AttachmentContents
            .Where(x => x.Id == id)
            .Select(x => x.Bytes)
            .SingleOrDefaultAsync(ct)
        ?? throw TrackerRules.Missing("Содержимое вложения не найдено.");
}

public sealed class AttachmentService(TrackerDb db, IAttachmentStorage storage)
{
    public const int Limit = 10 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // Callers pass only owners they have just created in an authorized command.
    public IReadOnlyList<FileInfoDto> Attach(
        Guid actor,
        AttachmentOwner owner,
        IReadOnlyList<FileInput>? files
    )
    {
        if (files is null || files.Count == 0)
            return [];
        if (files.Count > 10)
            throw TrackerRules.Invalid("Одновременно можно приложить не более 10 файлов.");

        var result = new List<FileInfoDto>(files.Count);
        foreach (var file in files)
        {
            if (file is null)
                throw TrackerRules.Invalid("Не передано вложение.");
            var name = TrackerRules.Text(file.FileName, "Имя файла", 255);
            if (name.Contains('/') || name.Contains('\\') || name.Contains(':') || name.Any(char.IsControl))
                throw TrackerRules.Invalid("Имя вложения не должно содержать путь или управляющие символы.");
            var bytes = file.Content;
            if (bytes is null || bytes.Length is < 1 or > Limit)
                throw TrackerRules.Invalid("Размер вложения должен быть от 1 байта до 10 МиБ.");
            var data = new Attachment
            {
                TicketId = owner.TicketId,
                CommentId = owner.CommentId,
                SubmissionId = owner.SubmissionId,
                ReviewDecisionId = owner.ReviewDecisionId,
                UploadedById = actor,
                FileName = name,
                MediaType = MediaType(name, bytes),
                ByteSize = bytes.Length
            };
            storage.Save(data, bytes);
            db.Attachments.Add(data);
            result.Add(ToDto(data));
        }
        return result;
    }

    public async Task<FilesDownload> Download(Guid actor, Guid fileId, CancellationToken ct)
    {
        var file = await db.Attachments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == fileId, ct)
            ?? throw TrackerRules.Missing("Вложение не найдено.");
        // The authorized project is derived from the concrete owner, never from a client-supplied project ID.
        var tickets = db.Tickets.AsQueryable();
        if (file.TicketId is Guid ticket)
            tickets = tickets.Where(t => t.Id == ticket);
        else if (file.CommentId is Guid comment)
            tickets = tickets.Where(t => db.Comments.Any(c => c.Id == comment && c.TicketId == t.Id));
        else if (file.SubmissionId is Guid attempt)
            tickets = tickets.Where(t => db.Submissions.Any(s => s.Id == attempt && s.TicketId == t.Id));
        else if (file.ReviewDecisionId is Guid review)
            tickets = tickets.Where(t => db.Submissions.Any(s => s.TicketId == t.Id
                && db.Decisions.Any(d => d.Id == review && d.SubmissionId == s.Id)));
        else
            throw TrackerRules.Missing("Владелец вложения не найден.");

        if (!await tickets.AnyAsync(t => db.Memberships.Any(
            m => m.ProjectId == t.ProjectId && m.UserId == actor && m.LeftAt == null), ct))
            throw TrackerRules.Denied("Вложение доступно только действующим участникам проекта.");
        return new FilesDownload(file.FileName, file.MediaType, await storage.Read(file.Id, ct));
    }

    public static FileInfoDto ToDto(Attachment file) =>
        new(file.Id, file.FileName, file.MediaType, file.ByteSize);

    private static string MediaType(string name, byte[] bytes)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        ReadOnlySpan<byte> data = bytes;
        if (extension == ".png" && data.Length >= 33 && data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && data.Slice(12, 4).SequenceEqual("IHDR"u8) && data.Slice(data.Length - 8, 4).SequenceEqual("IEND"u8))
            return "image/png";
        if (extension is ".jpg" or ".jpeg" && data.Length >= 8 && data[0] == 255 && data[1] == 216 && data[2] == 255
            && data[^2] == 255 && data[^1] == 217)
            return "image/jpeg";
        if (extension == ".webp" && data.Length >= 20 && data[..4].SequenceEqual("RIFF"u8)
            && data.Slice(8, 4).SequenceEqual("WEBP"u8)
            && (data.Slice(12, 4).SequenceEqual("VP8 "u8) || data.Slice(12, 4).SequenceEqual("VP8L"u8)
                || data.Slice(12, 4).SequenceEqual("VP8X"u8))
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4)) == data.Length - 8)
            return "image/webp";
        if (extension is ".txt" or ".log" or ".json")
        {
            try
            {
                var text = StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
                if (text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                    throw TrackerRules.Invalid("Текстовое вложение содержит двоичные данные.");
                if (extension == ".json")
                {
                    using var document = JsonDocument.Parse(text);
                    return "application/json";
                }
                return "text/plain; charset=utf-8";
            }
            catch (Exception ex) when (ex is DecoderFallbackException or JsonException)
            {
                throw TrackerRules.Invalid("Неверное содержимое текстового вложения.");
            }
        }
        throw TrackerRules.Invalid("Разрешены только файлы TXT, LOG, JSON, PNG, JPEG и WebP соответствующего типа.");
    }
}
