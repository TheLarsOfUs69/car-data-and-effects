using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Provides the two ShakeIt formulas (gain and frequency) from the embedded templates.
    /// The templates are plain ES5 (Jint) and read all engine data at runtime from the
    /// CarData.* properties; only the version and the timestamp in the header comment are replaced.
    /// </summary>
    public static class FormulaGenerator
    {
        public const string GainResourceName = "gain-formula.js";
        public const string FrequencyResourceName = "frequency-formula.js";

        public static string BuildGainScript()
        {
            return Build(GainResourceName);
        }

        public static string BuildFrequencyScript()
        {
            return Build(FrequencyResourceName);
        }

        private static string Build(string resourceName)
        {
            return ReadResource(resourceName)
                .Replace("%%VERSION%%", CarData.Version)
                .Replace("%%GENERATED_AT%%", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }

        private static string ReadResource(string resourceName)
        {
            var assembly = Assembly.GetExecutingAssembly();
            using (var stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("Embedded template not found: " + resourceName);
                }
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    return reader.ReadToEnd();
                }
            }
        }
    }
}
