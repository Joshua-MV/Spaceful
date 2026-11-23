using System.Buffers;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Scanning;

namespace Spaceful.Core.Duplicates;

/// <summary>Stable identity of a file on disk (volume + file index). Hard links share an identity.</summary>
public readonly record struct FileIdentity(uint VolumeSerial, ulong FileIndex);

/// <summary>
/// SHA-256 content hashing. Files are opened read-only with sharing that never blocks other
/// apps, read sequentially in 1 MiB chunks, and never executed or interpreted.
/// </summary>
public static class FileHasher
{
    public const int PartialHashBytes = 64 * 1024;
    private const int ChunkSize = 1024 * 1024;

    public sealed record HashOutcome(string Hash, long Length, FileIdentity? Identity);

    /// <summary>Hashes the first <paramref name="maxBytes"/> bytes (or the whole file if shorter).</summary>
    public static HashOutcome Hash(string path, long maxBytes, PauseToken pause, CancellationToken cancellation, Action<long>? onBytes = null)
    {
        using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.SequentialScan,
            BufferSize = 0, // we do our own buffering
        });

        FileIdentity? identity = TryGetIdentity(stream.SafeFileHandle);
        long length = stream.Length;
        long remaining = Math.Min(maxBytes, length);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            while (remaining > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                pause.WaitIfPaused(cancellation);

                int toRead = (int)Math.Min(buffer.Length, remaining);
                int read = stream.Read(buffer, 0, toRead);
                if (read == 0)
                {
                    break; // file shrank while reading; caller detects via length mismatch
                }

                hasher.AppendData(buffer, 0, read);
                remaining -= read;
                onBytes?.Invoke(read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new HashOutcome(Convert.ToHexString(hasher.GetHashAndReset()), length, identity);
    }

    public static string HashAll(string path) => Hash(path, long.MaxValue, PauseToken.None, CancellationToken.None).Hash;

    internal static FileIdentity? TryGetIdentity(SafeFileHandle handle)
    {
        if (NativeMethods.GetFileInformationByHandle(handle, out var info))
        {
            return new FileIdentity(info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
        }

        return null;
    }

    public static FileIdentity? TryGetIdentity(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return TryGetIdentity(handle);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
