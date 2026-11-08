using System.Text;
using ZstdSharp;

namespace Shotlink.Core.Projects.Export.Resolve;

/// <summary>
/// Encodes/decodes the Resolve <c>Clip</c> payload carried inside a
/// <c>Sm2MpVideoClip</c> <c>BtVideoInfo/Clip</c> (and its embedded audio counterpart).
///
/// The payload is a small frame with a fixed envelope followed by a Zstandard-compressed body:
/// <code>
///   bytes 0-3   : big-endian version (verified value 2)
///   bytes 4-7   : big-endian length of the remaining frame (bytes 8 .. end)
///   byte 8      : marker 0x81
///   bytes 9..   : Zstandard frame
/// </code>
///
/// The decompressed body is a length-prefixed TLV stream whose fields Resolve authored. The two
/// fields Shotlink rewrites are the directory path (tag <c>0x0a</c>, no trailing separator — Resolve
/// joins it with the filename) and the filename (tag <c>0x12</c>). Video clips additionally carry a
/// second filename occurrence (tag <c>0x32</c>); audio clips do not. Every other field (timestamp
/// <c>0x1a</c>, codec <c>0x2a</c>, GUID <c>0x3a</c>, opaque blob <c>0x68</c>, …) is preserved verbatim.
///
/// All length fields are raw byte counts of the UTF-8 encoding of the field, so Unicode names encode
/// correctly. The codec never emits a partially rewritten payload: any structural problem throws
/// before any byte is returned.
///
/// Envelope geometry note: the length field at bytes 4-7 counts the marker byte plus the Zstd frame
/// (bytes 8 .. end). The frame is therefore <c>remainderLen - 1</c> bytes long, because the marker
/// is part of the counted remainder but is not part of the frame.
/// </summary>
public sealed class ResolveClipPayloadCodec
{
    /// <summary>Big-endian version stored in the first four payload bytes.</summary>
    public const int EnvelopeVersion = 2;

    /// <summary>Marker byte at payload offset 8, immediately before the Zstandard frame.</summary>
    public const byte Marker = 0x81;

    /// <summary>TLV tag for the directory/path field (length-prefixed, UTF-8, no trailing separator).</summary>
    public const byte PathTag = 0x0a;

    /// <summary>TLV tag for the primary filename field (length-prefixed, UTF-8).</summary>
    public const byte PrimaryFilenameTag = 0x12;

    /// <summary>TLV tag for the secondary filename field present in video clip payloads (0x12 family).</summary>
    public const byte SecondaryFilenameTag = 0x32;

    /// <summary>
    /// TLV tag for the opaque media blob. Resolve writes the video and audio clip payloads with
    /// identical <c>0x68</c> blobs, so the exporter reuses the video payload's blob for the audio
    /// payload.
    /// </summary>
    public const byte Blob68Tag = 0x68;

    /// <summary>
    /// Number of leading envelope bytes before the Zstandard frame begins.
    /// </summary>
    public const int EnvelopeHeaderLength = 9;

    // ZstdSharp's Decompressor is not safe to reuse across frames: an Unwrap leaves internal state
    // that corrupts subsequent Unwrap calls, so both the decompressor and compressor are created
    // fresh per frame. (The compressor was already per-call; the decompressor is now matched.)
    private static Decompressor CreateDecompressor() => new();
    private static Compressor CreateCompressor() => new();

    /// <summary>
    /// Maximum size the decompressor will emit for a single frame. The template payloads are far
    /// smaller than this; it exists only as a guard against a malformed frame requesting a huge
    /// allocation.
    /// </summary>
    public const int MaxDecompressedSize = 4 * 1024 * 1024;

    /// <summary>
    /// Rewrites the directory path and filename fields of a Resolve clip payload so the exported
    /// clip points at <paramref name="absolutePath"/> while preserving every other field verbatim.
    ///
    /// The input is the exact bytes of a template <c>Clip</c> value (envelope + Zstd frame). The
    /// output has the same envelope shape, the same field order, and only the path/first-filename/
    /// (video) second-filename bytes changed, with their length fields updated.
    /// </summary>
    /// <param name="clipBlob">The original, template <c>Clip</c> payload (envelope + Zstd frame).</param>
    /// <param name="absolutePath">The resolved absolute path of the media file to reference.</param>
    /// <returns>The rewritten payload with the same envelope structure as <paramref name="clipBlob"/>.</returns>
    /// <exception cref="ResolveClipPayloadException">
    /// The envelope is malformed, the frame is not a valid Zstd frame, a required field is missing,
    /// or a rewritten field's UTF-8 length does not fit the one-byte length field.
    /// </exception>
    public byte[] RewritePathAndFileName(byte[] clipBlob, string absolutePath)
    {
        ArgumentNullException.ThrowIfNull(clipBlob);

        (var version, var remainderLen, var marker, var frame) = ParseEnvelope(clipBlob);

        var body = DecompressFrame(frame);

        var rewrittenBody = RewriteBody(body, absolutePath);

        var compressed = CreateCompressor().Wrap(rewrittenBody);
        var newFrame = compressed.ToArray();

        // The remainder is the marker byte plus the new compressed frame.
        var result = new byte[9 + newFrame.Length];
        // Version + remainder length + marker are identical in shape to the input envelope.
        Buffer.BlockCopy(clipBlob, 0, result, 0, 9);
        Buffer.BlockCopy(newFrame, 0, result, 9, newFrame.Length);
        // Rewrite the remainder length to match the new frame + marker.
        BinaryWriter.WriteBigEndian(result, 4, newFrame.Length + 1);

        return result;
    }

    /// <summary>
    /// Decodes a template clip payload and returns the directory path and the primary filename it
    /// references. Used by tests and diagnostics to confirm what a template clip points at.
    /// </summary>
    /// <param name="clipBlob">The clip payload (envelope + Zstd frame).</param>
    /// <param name="tag">The TLV field tag to extract.</param>
    /// <returns>The field value bytes, or <c>null</c> if the field is absent.</returns>
    /// <exception cref="ResolveClipPayloadException">The envelope or frame is malformed.</exception>
    public byte[]? ExtractField(byte[] clipBlob, byte tag)
    {
        ArgumentNullException.ThrowIfNull(clipBlob);

        var (_, _, _, frame) = ParseEnvelope(clipBlob);
        var body = DecompressFrame(frame);

        var index = 0;
        while (index + 2 <= body.Length)
        {
            var fieldTag = body[index];
            var declaredLength = body[index + 1];
            var actualLength = Math.Min(declaredLength, body.Length - (index + 2));
            if (fieldTag == tag)
                return body.AsSpan(index + 2, actualLength).ToArray();
            index += 2 + declaredLength;
            if (actualLength < declaredLength)
                break;
        }

        return null;
    }

    /// <summary>
    /// Decodes a template clip payload and returns the directory path and the primary filename it
    /// references. Used by tests and diagnostics to confirm what a template clip points at.
    /// </summary>
    /// <param name="clipBlob">The original template <c>Clip</c> payload (envelope + Zstd frame).</param>
    /// <returns>The decoded absolute directory path and primary filename.</returns>
    /// <exception cref="ResolveClipPayloadException">The envelope or frame is malformed, or a required field is missing.</exception>
    public (string Path, string FileName) DecodePathAndFileName(byte[] clipBlob)
    {
        ArgumentNullException.ThrowIfNull(clipBlob);

        var (_, _, _, frame) = ParseEnvelope(clipBlob);
        var body = DecompressFrame(frame);

        var path = string.Empty;
        var fileName = string.Empty;
        var sawPath = false;
        var sawFilename = false;

        var index = 0;
        while (index + 2 <= body.Length)
        {
            var tag = body[index];
            var length = body[index + 1];
            // The final field (an opaque blob) may be truncated in the template payload. Clamp the
            // field to the bytes that actually remain so decoding tolerates a truncated tail.
            var actualLength = Math.Min(length, body.Length - (index + 2));
            var value = body.AsSpan(index + 2, actualLength).ToArray();
            switch (tag)
            {
                case PathTag:
                    path = Encoding.UTF8.GetString(value);
                    if (path.Length >= 4 && path[0] == '/' && char.IsLetter(path[1]) && path[2] == ':' && path[3] == '\\')
                        path = path[1..]; // Resolve prefixes Windows drive paths with '/'.
                    sawPath = true;
                    break;
                case PrimaryFilenameTag:
                    fileName = Encoding.UTF8.GetString(value);
                    sawFilename = true;
                    break;
            }

            index += 2 + length;
            // A clamped (truncated) field is the last one in the body; stop walking.
            if (actualLength < length)
                break;
        }

        if (!sawPath)
            throw new ResolveClipPayloadException("Clip payload is missing the required path field (tag 0x0a).");
        if (!sawFilename)
            throw new ResolveClipPayloadException("Clip payload is missing the required filename field (tag 0x12).");

        return (path, fileName);
    }

    /// <summary>
    /// Parses the fixed envelope and returns the version, remainder length, marker, and Zstd frame.
    /// </summary>
    private static (int Version, int RemainderLength, byte Marker, byte[] Frame) ParseEnvelope(byte[] clipBlob)
    {
        if (clipBlob.Length < EnvelopeHeaderLength)
            throw new ResolveClipPayloadException(
                $"Clip payload is too short ({clipBlob.Length} bytes) to contain a {EnvelopeHeaderLength}-byte envelope.");

        var version = BinaryReader.ReadBigEndian(clipBlob, 0);
        var remainderLen = BinaryReader.ReadBigEndian(clipBlob, 4);
        var marker = clipBlob[8];
        // The length field covers the marker byte plus the Zstd frame (bytes 8 .. end), so the
        // expected total is 8 bytes of fixed header plus the remainder. The frame itself is one byte
        // shorter than the remainder because the marker is counted in the remainder but not the frame.
        var expectedLength = 8 + remainderLen;

        if (version != EnvelopeVersion)
            throw new ResolveClipPayloadException($"Unsupported clip payload version {version} (expected {EnvelopeVersion}).");

        if (marker != Marker)
            throw new ResolveClipPayloadException($"Unsupported clip payload marker 0x{marker:02x} (expected 0x{Marker:02x}).");

        if (remainderLen <= 0)
            throw new ResolveClipPayloadException("Clip payload remainder length must be positive.");

        if (clipBlob.Length != expectedLength)
            throw new ResolveClipPayloadException(
                $"Clip payload length {clipBlob.Length} does not match envelope remainder length {remainderLen} (expected {expectedLength}).");

        var frame = clipBlob.AsSpan(EnvelopeHeaderLength, remainderLen - 1).ToArray();
        return (version, remainderLen, marker, frame);
    }

    /// <summary>
    /// Walks the decompressed TLV body once, replacing the path and filename field values (and their
    /// one-byte lengths) in place while preserving every other byte. The body's field order is
    /// preserved; only the replaced field values change length.
    /// </summary>
    private static byte[] RewriteBody(byte[] body, string absolutePath)
    {
        var directory = Path.GetDirectoryName(absolutePath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new ResolveClipPayloadException("Clip path must include a parent directory.");
        // Resolve joins the directory field with the filename with no separator, and the known
        // Resolve‑authored template stores Windows drive paths without a leading slash
        // (for example E:\\Media). Write the bare directory so the exported clip resolves exactly
        // like the template. (DecodePathAndFileName still strips a leading slash defensively when
        // reading, so both directions tolerate either form.)
        var pathBytes = Encoding.UTF8.GetBytes(directory);
        var fileName = Path.GetFileName(absolutePath);
        ArgumentNullException.ThrowIfNull(fileName);
        var primaryBytes = Encoding.UTF8.GetBytes(fileName);

        var result = new List<byte>(body.Length);
        var sawPath = false;
        var sawPrimary = false;

        var index = 0;
        while (index + 2 <= body.Length)
        {
            var tag = body[index];
            var declaredLength = body[index + 1];
            // The final field (an opaque blob) may be truncated in the template payload. Clamp the
            // field to the bytes that actually remain so rewriting tolerates a truncated tail.
            var actualLength = Math.Min(declaredLength, body.Length - (index + 2));
            var value = body.AsSpan(index + 2, actualLength);

            if (tag == PathTag)
            {
                EmitField(result, PathTag, pathBytes);
                sawPath = true;
            }
            else if (tag == PrimaryFilenameTag)
            {
                EmitField(result, PrimaryFilenameTag, primaryBytes);
                sawPrimary = true;
            }
            else if (tag == SecondaryFilenameTag)
            {
                // Second filename occurrence only appears in video clips; rewrite it to keep the
                // exported clip's redundant path field consistent with the primary one.
                EmitField(result, SecondaryFilenameTag, primaryBytes);
            }
            else
            {
                // Preserve every other field verbatim.
                result.Add(tag);
                result.Add(declaredLength);
                result.AddRange(value);
            }

            index += 2 + declaredLength;
            // A clamped (truncated) field is the last one in the body; stop walking.
            if (actualLength < declaredLength)
                break;
        }

        if (!sawPath)
            throw new ResolveClipPayloadException("Clip payload is missing the required path field (tag 0x0a).");
        if (!sawPrimary)
            throw new ResolveClipPayloadException("Clip payload is missing the required filename field (tag 0x12).");

        return result.ToArray();
    }

    /// <summary>
    /// Makes an audio clip payload's <c>0x68</c> blob equal to a video clip payload's <c>0x68</c>
    /// blob. Resolve writes the video and audio clip payloads with identical <c>0x68</c> blobs, but
    /// the template ships them differing (the audio payload carries extra trailing bytes). This
    /// rewrites the audio payload's <c>0x68</c> field value to the video's while preserving the
    /// template's declared length so the exported shape matches what Resolve authored.
    /// </summary>
    /// <param name="audioPayload">The rewritten audio clip payload (envelope + Zstd frame).</param>
    /// <param name="videoPayload">The rewritten video clip payload (envelope + Zstd frame).</param>
    /// <returns>The audio payload with its <c>0x68</c> blob replaced by the video's.</returns>
    public byte[] MakeAudioBlobMatchVideo(byte[] audioPayload, byte[] videoPayload)
    {
        ArgumentNullException.ThrowIfNull(audioPayload);
        ArgumentNullException.ThrowIfNull(videoPayload);

        (var _, var _, var _, var videoFrame) = ParseEnvelope(videoPayload);
        var videoBody = DecompressFrame(videoFrame);
        var videoBlob = FindFieldValue(videoBody, Blob68Tag);
        if (videoBlob is null)
            return audioPayload; // No blob to match; leave the audio payload as-is.

        (var _, var _, var _, var audioFrame) = ParseEnvelope(audioPayload);
        var audioBody = DecompressFrame(audioFrame);
        var newAudioBody = ReplaceFieldValue(audioBody, Blob68Tag, videoBlob);
        if (newAudioBody is null)
            return audioPayload; // No 0x68 field in the audio payload; leave as-is.

        var newAudioFrame = CreateCompressor().Wrap(newAudioBody).ToArray();
        var result = new byte[EnvelopeHeaderLength + newAudioFrame.Length];
        Buffer.BlockCopy(audioPayload, 0, result, 0, EnvelopeHeaderLength);
        Buffer.BlockCopy(newAudioFrame, 0, result, EnvelopeHeaderLength, newAudioFrame.Length);
        BinaryWriter.WriteBigEndian(result, 4, newAudioFrame.Length + 1);

        return result;
    }

    private static byte[]? FindFieldValue(byte[] body, byte tag)
    {
        var index = 0;
        while (index + 2 <= body.Length)
        {
            var fieldTag = body[index];
            var declaredLength = body[index + 1];
            var actualLength = Math.Min(declaredLength, body.Length - (index + 2));
            if (fieldTag == tag)
                return body.AsSpan(index + 2, actualLength).ToArray();
            index += 2 + declaredLength;
            if (actualLength < declaredLength)
                break;
        }

        return null;
    }

    private static byte[]? ReplaceFieldValue(byte[] body, byte tag, byte[] newValue)
    {
        var result = new List<byte>(body.Length);
        var index = 0;
        var replaced = false;
        while (index + 2 <= body.Length)
        {
            var fieldTag = body[index];
            var declaredLength = body[index + 1];
            var actualLength = Math.Min(declaredLength, body.Length - (index + 2));
            var value = body.AsSpan(index + 2, actualLength);
            if (fieldTag == tag && !replaced)
            {
                // Keep the template's declared length; only the value changes.
                result.Add(fieldTag);
                result.Add(declaredLength);
                result.AddRange(newValue);
                replaced = true;
            }
            else
            {
                result.Add(fieldTag);
                result.Add(declaredLength);
                result.AddRange(value);
            }

            index += 2 + declaredLength;
            if (actualLength < declaredLength)
                break;
        }

        return replaced ? result.ToArray() : null;
    }

    private static byte[] DecompressFrame(byte[] frame)
    {
        var output = new byte[MaxDecompressedSize];
        var length = CreateDecompressor().Unwrap(frame, output.AsSpan());
        return output.AsSpan(0, length).ToArray();
    }

    /// <summary>
    /// Appends a length-prefixed field to <paramref name="builder"/>. The one-byte length field
    /// records the UTF-8 byte length of <paramref name="value"/>; a length beyond 255 cannot be
    /// represented and throws rather than emitting a broken field.
    /// </summary>
    private static void EmitField(List<byte> builder, byte tag, byte[] value)
    {
        if (value.Length > 255)
            throw new ResolveClipPayloadException(
                $"Clip payload field is {value.Length} bytes, which exceeds the one-byte length field maximum of 255.");

        builder.Add(tag);
        builder.Add((byte)value.Length);
        builder.AddRange(value);
    }

    /// <summary>
    /// Minimal big-endian reader/writer so the envelope uses network byte order without pulling in
    /// a helper dependency.
    /// </summary>
    private static class BinaryReader
    {
        public static int ReadBigEndian(byte[] buffer, int offset) =>
            (buffer[offset] << 24)
            | (buffer[offset + 1] << 16)
            | (buffer[offset + 2] << 8)
            | buffer[offset + 3];
    }

    private static class BinaryWriter
    {
        public static void WriteBigEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }
    }
}

/// <summary>
/// Thrown when a Resolve clip payload cannot be understood or rewritten. The exporter treats this
/// as a per-clip failure (skip and count) rather than a fatal export error.
/// </summary>
public sealed class ResolveClipPayloadException : Exception
{
    /// <inheritdoc />
    public ResolveClipPayloadException(string message) : base(message)
    {
    }
}
