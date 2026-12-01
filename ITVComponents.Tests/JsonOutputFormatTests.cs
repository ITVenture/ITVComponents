using System;
using System.IO;
using System.Text;
using ITVComponents.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Tests
{
    /// <summary>
    /// Issue Json 02: output read by other systems - non-ASCII text stays raw (as under 4.x), HTML-sensitive characters
    /// stay escaped, and the line break follows the TextWriter.
    /// </summary>
    [TestClass]
    public class JsonOutputFormatTests
    {
        public class Attachment
        {
            public string Title { get; set; }

            public string Note { get; set; }
        }

        private static Attachment Sample() => new Attachment { Title = "Beilage Rückzahlung äöü é €", Note = "a&b <c> 'd'" };

        [TestMethod]
        [DataRow(SerializationTypingMode.StaticTyping)]
        [DataRow(SerializationTypingMode.NativePolymorphism)]
        [DataRow(SerializationTypingMode.EnvelopePolymorphism)]
        public void NonAscii_Text_Is_Written_Raw(SerializationTypingMode mode)
        {
            var json = JsonHelper.ToJson(Sample(), mode);

            StringAssert.Contains(json, "Beilage Rückzahlung äöü é €");
            Assert.IsFalse(json.Contains("\\u00FC", StringComparison.OrdinalIgnoreCase), json);
        }

        [TestMethod]
        [DataRow(SerializationTypingMode.StaticTyping)]
        [DataRow(SerializationTypingMode.EnvelopePolymorphism)]
        public void Html_Sensitive_Characters_Stay_Escaped(SerializationTypingMode mode)
        {
            var json = JsonHelper.ToJson(Sample(), mode);

            Assert.IsFalse(json.Contains("a&b"), json);
            Assert.IsFalse(json.Contains("<c>"), json);
            StringAssert.Contains(json, "\\u0026");
            StringAssert.Contains(json, "\\u003C");
        }

        [TestMethod]
        public void NonAscii_Text_Round_Trips()
        {
            var json = JsonHelper.ToJson(Sample(), SerializationTypingMode.StaticTyping);
            var back = JsonHelper.FromJsonString<Attachment>(json, SerializationTypingMode.StaticTyping);

            Assert.AreEqual(Sample().Title, back.Title);
            Assert.AreEqual(Sample().Note, back.Note);
        }

        [TestMethod]
        public void TextWriter_With_Lf_Writes_Only_Lf()
        {
            using var writer = new StringWriter { NewLine = "\n" };

            JsonHelper.WriteObject(Sample(), SerializationTypingMode.StaticTyping, writer);

            var json = writer.ToString();
            StringAssert.Contains(json, "\n");
            Assert.IsFalse(json.Contains('\r'), json);
            StringAssert.Contains(json, "Beilage Rückzahlung");
        }

        [TestMethod]
        public void TextWriter_With_CrLf_Writes_CrLf()
        {
            using var writer = new StringWriter { NewLine = "\r\n" };

            JsonHelper.WriteObject(Sample(), SerializationTypingMode.StaticTyping, writer);

            var json = writer.ToString();
            StringAssert.Contains(json, "\r\n");
            Assert.IsFalse(json.Replace("\r\n", string.Empty).Contains('\n'), json);
        }

        [TestMethod]
        public void TextWriter_Setting_Does_Not_Leak_Into_Later_Calls()
        {
            using (var writer = new StringWriter { NewLine = "\n" })
            {
                JsonHelper.WriteObject(Sample(), SerializationTypingMode.StaticTyping, writer);
            }

            var json = JsonHelper.ToJson(Sample(), SerializationTypingMode.StaticTyping);
            StringAssert.Contains(json, Environment.NewLine);
        }

        [TestMethod]
        public void TextWriter_With_Unsupported_NewLine_Throws_Before_Writing()
        {
            using var writer = new StringWriter { NewLine = "\r" };

            Assert.ThrowsExactly<NotSupportedException>(() =>
                JsonHelper.WriteObject(Sample(), SerializationTypingMode.StaticTyping, writer));
            Assert.AreEqual(string.Empty, writer.ToString());
        }

        [TestMethod]
        public void File_Written_Through_Utf8_Writer_Has_No_Bom_And_Lf()
        {
            var path = Path.Combine(Path.GetTempPath(), $"json02-{Guid.NewGuid():N}.json");
            try
            {
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" })
                {
                    JsonHelper.WriteObject(Sample(), SerializationTypingMode.StaticTyping, writer);
                }

                var bytes = File.ReadAllBytes(path);
                Assert.AreNotEqual(0xEF, bytes[0]);
                var text = Encoding.UTF8.GetString(bytes);
                Assert.IsFalse(text.Contains('\r'));
                StringAssert.Contains(text, "Beilage Rückzahlung äöü é €");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
