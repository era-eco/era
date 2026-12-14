using System;
using System.Collections.Generic;

namespace Era.Ude.Desktop
{
    public sealed class StarterTemplate
    {
        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public string Category { get; private set; }
        public string SuggestedFileName { get; private set; }
        public string Description { get; private set; }
        public string Code { get; private set; }

        public StarterTemplate(
            string id,
            string displayName,
            string category,
            string suggestedFileName,
            string description,
            string code)
        {
            Id = id ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            Category = category ?? string.Empty;
            SuggestedFileName = suggestedFileName ?? string.Empty;
            Description = description ?? string.Empty;
            Code = code ?? string.Empty;
        }
    }

    public static class EnterpriseTemplates
    {
        private const string BlankTemplateCode =
            "// Blank ERA Module\r\n" +
            "function main {\r\n" +
            "    print \"Hello, ERA!\";\r\n" +
            "}\r\n";

        private const string TypeModelTemplateCode =
            "// ERA Type & Constructor Model\r\n" +
            "type Main {\r\n" +
            "    function main {\r\n" +
            "        int roll = 10;\r\n" +
            "        String fullName = \"Gokulprasath\";\r\n" +
            "        Student student = new Student using fullName and roll;\r\n" +
            "        print student.name, student.number;\r\n" +
            "    }\r\n" +
            "}\r\n" +
            "\r\n" +
            "type Student {\r\n" +
            "    int number;\r\n" +
            "    String name;\r\n" +
            "    Student using name and number {\r\n" +
            "        set name = name;\r\n" +
            "        set number = number;\r\n" +
            "    }\r\n" +
            "}\r\n";

        private const string ServicePipelineTemplateCode =
            "// Collections & Control Flow Pipeline\r\n" +
            "function scoreItem using int index and int baseScore returns int {\r\n" +
            "    return baseScore + (index * 10);\r\n" +
            "}\r\n" +
            "\r\n" +
            "function main {\r\n" +
            "    List of String stages = new List of String;\r\n" +
            "    stages.add using \"ingest\";\r\n" +
            "    stages.add using \"validate\";\r\n" +
            "    stages.add using \"emit\";\r\n" +
            "\r\n" +
            "    int totalScore = 0;\r\n" +
            "    int processed = 0;\r\n" +
            "    loop int i = 0; i < stages.size; i++ {\r\n" +
            "        int itemScore = scoreItem using i and 15;\r\n" +
            "        if itemScore >= 25 {\r\n" +
            "            totalScore = totalScore + itemScore;\r\n" +
            "            processed = processed + 1;\r\n" +
            "            print stages.get(i), itemScore;\r\n" +
            "        }\r\n" +
            "    }\r\n" +
            "    print \"processed=\", processed, \"total=\", totalScore;\r\n" +
            "}\r\n";

        private static readonly StarterTemplate[] Templates = new StarterTemplate[]
        {
            new StarterTemplate(
                "blank",
                "Blank ERA Module",
                "Core",
                "main.era",
                "Clean entry-point module with function main.",
                BlankTemplateCode),
            new StarterTemplate(
                "type_model",
                "Type & Constructor Model",
                "Core OOP",
                "student_model.era",
                "Defines type Student with constructor using-parameters and type Main entry point.",
                TypeModelTemplateCode),
            new StarterTemplate(
                "core_arithmetic",
                "v0.2.0 Core Arithmetic & Collections",
                "Sample",
                "sample.era",
                "Demonstrates functions, primitive numeric types, List of String, and loops.",
                EditorHelper.DefaultSampleCode),
            new StarterTemplate(
                "edk_showcase",
                "EDK v0.3.0 Enterprise Showcase",
                "Enterprise EDK",
                "edk_demo.era",
                "Showcases ERA EDK logging, JSON parsing, SHA-256 hashing, and compiler file objects.",
                EditorHelper.EdkSampleCode),
            new StarterTemplate(
                "service_pipeline",
                "Collections & Control Flow Pipeline",
                "Sample",
                "pipeline.era",
                "Processes a List of String through a loop, conditional filter, and arithmetic accumulator.",
                ServicePipelineTemplateCode)
        };

        public static IList<StarterTemplate> GetAll()
        {
            var result = new List<StarterTemplate>(Templates.Length);
            for (int i = 0; i < Templates.Length; i++)
            {
                result.Add(Templates[i]);
            }
            return result;
        }

        public static StarterTemplate FindById(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }
            for (int i = 0; i < Templates.Length; i++)
            {
                if (string.Equals(Templates[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return Templates[i];
                }
            }
            return null;
        }

        public static void RecordRecentFile(IList<string> recentFiles, string fullPath, int maxEntries)
        {
            if (recentFiles == null || string.IsNullOrEmpty(fullPath))
            {
                return;
            }

            string normalized = fullPath.Trim();
            if (normalized.Length == 0)
            {
                return;
            }

            if (maxEntries <= 0)
            {
                recentFiles.Clear();
                return;
            }

            for (int i = recentFiles.Count - 1; i >= 0; i--)
            {
                if (string.Equals(recentFiles[i], normalized, StringComparison.OrdinalIgnoreCase))
                {
                    recentFiles.RemoveAt(i);
                }
            }

            recentFiles.Insert(0, normalized);

            while (recentFiles.Count > maxEntries)
            {
                recentFiles.RemoveAt(recentFiles.Count - 1);
            }
        }
    }
}
