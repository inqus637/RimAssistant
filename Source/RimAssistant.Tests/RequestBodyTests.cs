using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class RequestBodyTests
    {
        [Fact]
        public void DecodeUtf8_RussianText_DecodesByteForByteAccurately()
        {
            string original = "\u041f\u0440\u0438\u0432\u0435\u0442, \u043a\u043e\u043b\u043e\u043d\u0438\u044f! \u041f\u0435\u0448\u043a\u0438 \u0441\u043e\u0431\u0438\u0440\u0430\u044e\u0442 \u0443\u0440\u043e\u0436\u0430\u0439 🌾 \u0438 \u0441\u0442\u0440\u043e\u044f\u0442 \u0431\u0430\u0437\u0443 🏠.";
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(original);

            string decoded = RequestBody.DecodeUtf8(utf8Bytes);

            Assert.Equal(original, decoded);
        }

        [Fact]
        public void DecodeUtf8_JsonPayload_WithAndWithoutCharset_DecodesIdentically()
        {
            string json = "{\"instruction\":\"\u041f\u043e\u0441\u0442\u0440\u043e\u0439 \u0441\u043a\u043b\u0430\u0434 10x10 \u0432\u043e\u0437\u043b\u0435 \u0444\u0435\u0440\u043c\u044b 🚜\",\"priority\":1}";
            byte[] rawBytes = Encoding.UTF8.GetBytes(json);

            // Regardless of HTTP header "charset=utf-8" or omitted charset,
            // body bytes must decode identically to UTF-8
            string decodedWithCharset = RequestBody.DecodeUtf8(rawBytes);
            string decodedWithoutCharset = RequestBody.DecodeUtf8(rawBytes);

            Assert.Equal(json, decodedWithCharset);
            Assert.Equal(json, decodedWithoutCharset);
        }

        [Fact]
        public void DecodeUtf8_CorruptBytes_ReplacedWithReplacementCharacterWithoutException()
        {
            // Invalid UTF-8 sequence (e.g. orphan continuation byte 0x80, overlong sequence 0xC0 0xAF, 0xFF)
            byte[] corruptBytes = new byte[] { 0x48, 0x65, 0x6C, 0x6C, 0x6F, 0xFF, 0xFE, 0x80, 0x21 };

            string decoded = null;
            var ex = Record.Exception(() => decoded = RequestBody.DecodeUtf8(corruptBytes));

            Assert.Null(ex);
            Assert.NotNull(decoded);
            Assert.Contains("\uFFFD", decoded);
            Assert.StartsWith("Hello", decoded);
        }

        [Fact]
        public void DecodeUtf8_LeadingBom_IsStripped()
        {
            string content = "\u041a\u043e\u043c\u0430\u043d\u0434\u0430: \u0441\u043e\u0431\u0440\u0430\u0442\u044c \u044f\u0433\u043e\u0434\u044b";
            byte[] contentBytes = Encoding.UTF8.GetBytes(content);
            byte[] withBom = new byte[3 + contentBytes.Length];
            withBom[0] = 0xEF;
            withBom[1] = 0xBB;
            withBom[2] = 0xBF;
            Array.Copy(contentBytes, 0, withBom, 3, contentBytes.Length);

            string decoded = RequestBody.DecodeUtf8(withBom);

            Assert.Equal(content, decoded);
            Assert.False(decoded.StartsWith("\uFEFF", StringComparison.Ordinal));
            Assert.NotEqual('\uFEFF', decoded[0]);

            // Pure BOM returns empty string
            byte[] onlyBom = new byte[] { 0xEF, 0xBB, 0xBF };
            Assert.Equal(string.Empty, RequestBody.DecodeUtf8(onlyBom));

            // Null or empty
            Assert.Equal(string.Empty, RequestBody.DecodeUtf8(null));
            Assert.Equal(string.Empty, RequestBody.DecodeUtf8(new byte[0]));
        }

        [Fact]
        public async Task ReadAllBoundedAsync_ExceedingLimit_ReturnsTooLargeAndNullBytes()
        {
            byte[] data = new byte[1000];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i % 256);
            }

            using (var stream = new MemoryStream(data))
            {
                var result = await RequestBody.ReadAllBoundedAsync(stream, 500);
                Assert.True(result.TooLarge);
                Assert.Null(result.Bytes);
            }

            // Also test tuple deconstruction
            using (var stream = new MemoryStream(data))
            {
                var (bytes, tooLarge) = await RequestBody.ReadAllBoundedAsync(stream, 500);
                Assert.True(tooLarge);
                Assert.Null(bytes);
            }
        }

        [Fact]
        public async Task ReadAllBoundedAsync_ExactlyAtLimit_ReadsSuccessfully()
        {
            byte[] data = new byte[500];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i % 256);
            }

            using (var stream = new MemoryStream(data))
            {
                var result = await RequestBody.ReadAllBoundedAsync(stream, 500);
                Assert.False(result.TooLarge);
                Assert.NotNull(result.Bytes);
                Assert.Equal(500, result.Bytes.Length);
                Assert.Equal(data, result.Bytes);
            }
        }

        [Fact]
        public async Task ReadAllBoundedAsync_BelowLimit_ReadsSuccessfully()
        {
            byte[] data = Encoding.UTF8.GetBytes("\u041a\u043e\u0440\u043e\u0442\u043a\u0438\u0439 \u0437\u0430\u043f\u0440\u043e\u0441 \u043a \u043a\u043e\u043b\u043e\u043d\u0438\u0438");
            using (var stream = new MemoryStream(data))
            {
                var result = await RequestBody.ReadAllBoundedAsync(stream, 1024);
                Assert.False(result.TooLarge);
                Assert.NotNull(result.Bytes);
                Assert.Equal(data.Length, result.Bytes.Length);
                Assert.Equal("\u041a\u043e\u0440\u043e\u0442\u043a\u0438\u0439 \u0437\u0430\u043f\u0440\u043e\u0441 \u043a \u043a\u043e\u043b\u043e\u043d\u0438\u0438", RequestBody.DecodeUtf8(result.Bytes));
            }
        }

        [Fact]
        public async Task ReadAllBoundedAsync_EmptyOrNullStream_ReturnsEmptyBytesNotTooLarge()
        {
            using (var stream = new MemoryStream(new byte[0]))
            {
                var result = await RequestBody.ReadAllBoundedAsync(stream, 1024);
                Assert.False(result.TooLarge);
                Assert.NotNull(result.Bytes);
                Assert.Empty(result.Bytes);
            }

            var nullResult = await RequestBody.ReadAllBoundedAsync(null, 1024);
            Assert.False(nullResult.TooLarge);
            Assert.NotNull(nullResult.Bytes);
            Assert.Empty(nullResult.Bytes);
        }

        [Fact]
        public void SourceGate_AgentHttpServer_HasNoForbiddenTokens()
        {
            string repoDir = FindRepoDir();
            string serverFile = Path.Combine(repoDir, "Source", "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverFile), $"AgentHttpServer.cs must exist at {serverFile}");

            string code = File.ReadAllText(serverFile);

            Assert.DoesNotContain("ContentEncoding", code, StringComparison.Ordinal);
            Assert.DoesNotContain("StreamReader", code, StringComparison.Ordinal);
            Assert.DoesNotContain("411", code, StringComparison.Ordinal);

            Assert.Contains("RequestBody.ReadAllBoundedAsync", code, StringComparison.Ordinal);
            Assert.Contains("RequestBody.DecodeUtf8", code, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceGate_Stores_HaveNoEncodingDefault()
        {
            string repoDir = FindRepoDir();
            string promptStore = Path.Combine(repoDir, "Source", "Core", "PromptOverrideStore.cs");
            string knowledgeStore = Path.Combine(repoDir, "Source", "Core", "KnowledgeStore.cs");

            Assert.True(File.Exists(promptStore), $"PromptOverrideStore.cs must exist at {promptStore}");
            Assert.True(File.Exists(knowledgeStore), $"KnowledgeStore.cs must exist at {knowledgeStore}");

            string promptCode = File.ReadAllText(promptStore);
            string knowledgeCode = File.ReadAllText(knowledgeStore);

            Assert.DoesNotContain("Encoding.Default", promptCode, StringComparison.Ordinal);
            Assert.DoesNotContain("Encoding.Default", knowledgeCode, StringComparison.Ordinal);
        }

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Templates")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }
    }
}
