using System.Globalization;
using System.Text;
using SampleApp.Core.Models;

namespace SampleApp.Core.Data;

public static class DatasetCsvCodec
{
    private const string Header = "Id,X1,X2,Y,IsActive,Label,Notes";

    public static string Serialize(IEnumerable<DataPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        var sb = new StringBuilder();
        sb.AppendLine(Header);

        foreach (var point in points)
        {
            sb.Append(point.Id.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(point.X1.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(point.X2.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(point.Y.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(point.IsActive ? "true" : "false");
            sb.Append(',');
            sb.Append(EscapeField(point.Label));
            sb.Append(',');
            sb.AppendLine(EscapeField(point.Notes));
        }

        return sb.ToString();
    }

    public static IReadOnlyList<DataPoint> Deserialize(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);

        var records = ParseRecords(csv);
        if (records.Count == 0)
        {
            return [];
        }

        var result = new List<DataPoint>(Math.Max(0, records.Count - 1));
        var startIndex = IsHeaderRow(records[0]) ? 1 : 0;

        for (var i = startIndex; i < records.Count; i++)
        {
            var fields = records[i];
            if (fields.Count == 1 && string.IsNullOrWhiteSpace(fields[0]))
            {
                continue;
            }

            if (fields.Count < 4)
            {
                throw new FormatException($"CSV row {i + 1} has {fields.Count} fields; expected at least 4.");
            }

            var id = int.Parse(fields[0], CultureInfo.InvariantCulture);
            var x1 = double.Parse(fields[1], CultureInfo.InvariantCulture);
            var x2 = double.Parse(fields[2], CultureInfo.InvariantCulture);
            var y = double.Parse(fields[3], CultureInfo.InvariantCulture);
            var isActive = fields.Count < 5 || string.IsNullOrWhiteSpace(fields[4]) || bool.Parse(fields[4]);
            var label = fields.Count >= 6 ? fields[5] : string.Empty;
            var notes = fields.Count >= 7 ? fields[6] : string.Empty;

            result.Add(new DataPoint(id, x1, x2, y, isActive, label, notes));
        }

        return result;
    }

    private static bool IsHeaderRow(IReadOnlyList<string> fields)
    {
        return fields.Count >= 4 && string.Equals(fields[0].Trim(), "Id", StringComparison.OrdinalIgnoreCase);
    }

    private static string EscapeField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    private static List<List<string>> ParseRecords(string csv)
    {
        var records = new List<List<string>>();
        var currentRecord = new List<string>();
        var currentField = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var ch = csv[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(ch);
                }

                continue;
            }

            if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == ',')
            {
                currentRecord.Add(currentField.ToString());
                currentField.Clear();
            }
            else if (ch == '\r')
            {
                currentRecord.Add(currentField.ToString());
                currentField.Clear();
                records.Add(currentRecord);
                currentRecord = [];

                if (i + 1 < csv.Length && csv[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (ch == '\n')
            {
                currentRecord.Add(currentField.ToString());
                currentField.Clear();
                records.Add(currentRecord);
                currentRecord = [];
            }
            else
            {
                currentField.Append(ch);
            }
        }

        if (currentField.Length > 0 || currentRecord.Count > 0)
        {
            currentRecord.Add(currentField.ToString());
            records.Add(currentRecord);
        }

        return records;
    }
}
