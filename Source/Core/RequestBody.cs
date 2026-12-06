using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace RimAssistant.Core
{
    /// <summary>
    /// Result of a bounded stream read operation.
    /// </summary>
    public struct BoundedReadResult
    {
        public byte[] Bytes { get; }
        public bool TooLarge { get; }

        public BoundedReadResult(byte[] bytes, bool tooLarge)
        {
            Bytes = bytes;
            TooLarge = tooLarge;
        }

        public void Deconstruct(out byte[] bytes, out bool tooLarge)
        {
            bytes = Bytes;
            tooLarge = TooLarge;
        }

        public static implicit operator byte[](BoundedReadResult result) => result.Bytes;
    }

    /// <summary>
    /// Thrown when request body exceeds maximum allowed size.
    /// </summary>
    public sealed class RequestBodyTooLargeException : Exception
    {
        public RequestBodyTooLargeException()
            : base($"request body too large: limit is {RequestGuard.MaxRequestBodyBytes} bytes")
        {
        }

        public RequestBodyTooLargeException(long maxBytes)
            : base($"request body too large: limit is {maxBytes} bytes")
        {
        }
    }

    /// <summary>
    /// Pure BCL helper for reading and decoding HTTP request bodies.
    /// Protects against oversized payloads (both Content-Length and chunked)
    /// and ensures strict UTF-8 decoding independent of process locale or missing charset.
    /// </summary>
    public static class RequestBody
    {
        public const int ChunkSize = 8192;

        /// <summary>
        /// Reads at most <paramref name="maxBytes"/> + 1 asynchronously.
        /// If the stream contains more than <paramref name="maxBytes"/>,
        /// returns <see cref="BoundedReadResult"/> with TooLarge = true and Bytes = null.
        /// </summary>
        public static async Task<BoundedReadResult> ReadAllBoundedAsync(Stream stream, long maxBytes)
        {
            if (stream == null)
            {
                return new BoundedReadResult(new byte[0], false);
            }

            if (maxBytes < 0)
            {
                return new BoundedReadResult(null, true);
            }

            long limit = maxBytes + 1;
            using (var ms = new MemoryStream())
            {
                byte[] buffer = new byte[ChunkSize];
                long totalRead = 0;

                while (true)
                {
                    int toRead = (int)Math.Min((long)buffer.Length, limit - totalRead);
                    if (toRead <= 0)
                    {
                        return new BoundedReadResult(null, true);
                    }

                    int read = await stream.ReadAsync(buffer, 0, toRead).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    totalRead += read;
                    if (totalRead > maxBytes)
                    {
                        return new BoundedReadResult(null, true);
                    }

                    ms.Write(buffer, 0, read);
                }

                return new BoundedReadResult(ms.ToArray(), false);
            }
        }

        /// <summary>
        /// Decodes bytes strictly as UTF-8 without throwing exceptions on corrupt bytes
        /// (replaces with U+FFFD) and strips a single leading UTF-8 BOM if present.
        /// </summary>
        public static string DecodeUtf8(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            int offset = 0;
            int length = bytes.Length;

            // Remove one leading UTF-8 byte order mark (0xEF, 0xBB, 0xBF)
            if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                offset = 3;
                length -= 3;
            }

            if (length == 0)
            {
                return string.Empty;
            }

            var encoding = new UTF8Encoding(false, false);
            string result = encoding.GetString(bytes, offset, length);

            if (result.Length > 0 && result[0] == '\uFEFF')
            {
                result = result.Substring(1);
            }

            return result;
        }
    }
}
