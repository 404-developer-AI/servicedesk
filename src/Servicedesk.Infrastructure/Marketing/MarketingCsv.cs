using System.Text;

namespace Servicedesk.Infrastructure.Marketing;

public sealed record MarketingCsvRow(int Line, IReadOnlyList<string> Cells);

/// A parsed file, or <see cref="Error"/> with the reason it was refused.
public sealed record MarketingCsvFile(
    IReadOnlyList<string> Headers, IReadOnlyList<MarketingCsvRow> Rows, char Delimiter, string? Error)
{
    public static MarketingCsvFile Fail(string error) => new([], [], ',', error);
}

/// Reads an address export (Mailchimp, Excel, Outlook): RFC 4180 quoting,
/// comma / semicolon / tab detected from the header, UTF-8 with a Latin-1
/// fallback (Excel's plain "CSV" on a Belgian Windows). The first row is
/// always the header.
public static class MarketingCsv
{
    public const int MaxColumns = 100;
    public const int MaxCellLength = 4000;

    public static MarketingCsvFile Parse(byte[] content, int maxRows)
    {
        // A zip header means a real .xlsx was uploaded.
        if (content.Length >= 4 && content[0] == 'P' && content[1] == 'K' && content[2] == 3 && content[3] == 4)
            return MarketingCsvFile.Fail("This is an Excel workbook. Save it as CSV first (File → Save as → CSV UTF-8).");

        var text = Decode(content);
        if (text.Contains('\0')) return MarketingCsvFile.Fail("This is not a text file. Save the list as CSV UTF-8.");
        if (string.IsNullOrWhiteSpace(text)) return MarketingCsvFile.Fail("The file is empty.");

        var delimiter = DetectDelimiter(text);
        var rows = new List<MarketingCsvRow>();
        IReadOnlyList<string>? headers = null;
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var line = 1;
        var rowLine = 1;

        // Returns an error, or null to go on.
        string? EndRow()
        {
            cells.Add(cell.ToString().Trim());
            cell.Clear();
            var blank = cells.All(c => c.Length == 0);
            if (!blank)
            {
                if (cells.Count > MaxColumns) return $"Line {rowLine} has more than {MaxColumns} columns.";
                if (headers is null) headers = cells.ToArray();
                else if (rows.Count >= maxRows) return $"The file has more than {maxRows} rows. Split it, or raise the limit under Settings → Mail → Marketing.";
                else rows.Add(new MarketingCsvRow(rowLine, cells.ToArray()));
            }
            cells.Clear();
            return null;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') line++;
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.ToString().Trim().Length == 0) { cell.Clear(); quoted = true; }
            else if (c == delimiter) { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') { i++; line++; }
                else if (c == '\r') line++;
                if (EndRow() is { } error) return MarketingCsvFile.Fail(error);
                rowLine = line;
            }
            else cell.Append(c);

            if (cell.Length > MaxCellLength)
                return MarketingCsvFile.Fail($"Line {rowLine} has a cell of more than {MaxCellLength} characters. Check the quotes in the file.");
        }
        if (quoted) return MarketingCsvFile.Fail($"The quote opened on line {rowLine} is never closed.");
        if (EndRow() is { } last) return MarketingCsvFile.Fail(last);

        if (headers is null) return MarketingCsvFile.Fail("The file is empty.");
        return rows.Count == 0
            ? MarketingCsvFile.Fail("The file has only one row. The first row must hold the column names.")
            : new MarketingCsvFile(headers, rows, delimiter, null);
    }

    private static string Decode(byte[] content)
    {
        if (content.Length >= 2 && content[0] == 0xFF && content[1] == 0xFE)
            return Encoding.Unicode.GetString(content, 2, content.Length - 2);
        var start = content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF ? 3 : 0;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content, start, content.Length - start);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(content);
        }
    }

    private static char DetectDelimiter(string text)
    {
        int comma = 0, semicolon = 0, tab = 0;
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (c is '\n' or '\r')
            {
                if (comma + semicolon + tab > 0) break;
                continue;
            }
            if (c == ',') comma++;
            else if (c == ';') semicolon++;
            else if (c == '\t') tab++;
        }
        if (semicolon > comma && semicolon >= tab) return ';';
        return tab > comma ? '\t' : ',';
    }
}

/// Which column holds what (index in the header row; null = not in the file).
public sealed record MarketingImportMapping(int Email, int? FirstName, int? LastName, int? CompanyName, int? Tags)
{
    /// A first guess from the usual export headers (EN / NL / FR).
    public static MarketingImportMapping Guess(IReadOnlyList<string> headers)
    {
        int? Find(params string[] names)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                var h = new string(headers[i].ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                if (names.Contains(h)) return i;
            }
            return null;
        }
        return new MarketingImportMapping(
            Find("email", "emailaddress", "emailadres", "mail", "mailadres", "adresseemail", "email1value") ?? -1,
            Find("firstname", "voornaam", "prénom", "prenom", "givenname"),
            Find("lastname", "achternaam", "familienaam", "naam", "nom", "surname", "name"),
            Find("company", "companyname", "bedrijf", "bedrijfsnaam", "firma", "société", "societe", "organization", "organisation", "organisatie"),
            Find("tags", "tag", "labels"));
    }
}
