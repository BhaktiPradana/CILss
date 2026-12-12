using System;
using System.Text;

namespace LssTraining.Web.Common
{

    public static class CsvUtility
    {

        public static string Escape(string? field)
        {
            if (string.IsNullOrEmpty(field)) return string.Empty;
            return field.Replace("\"", "\"\"");
        }

        public static byte[] ToUtf8BomBytes(string csvContent)
        {
            var preamble = Encoding.UTF8.GetPreamble();
            var bytes = Encoding.UTF8.GetBytes(csvContent);
            var fileBytes = new byte[preamble.Length + bytes.Length];
            Buffer.BlockCopy(preamble, 0, fileBytes, 0, preamble.Length);
            Buffer.BlockCopy(bytes, 0, fileBytes, preamble.Length, bytes.Length);
            return fileBytes;
        }
    }
}
