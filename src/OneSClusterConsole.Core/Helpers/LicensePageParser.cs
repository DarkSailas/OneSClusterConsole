using System.Net;
using System.Text.RegularExpressions;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Helpers;

/// <summary>
/// Разбор веб-мониторов серверов лицензий: 1С:СЛК 3.0 (главная страница), Guardant (monitor.htm),
/// Sentinel Admin Control Center (_int_/tab_feat.html). Разметка та же, что разбирает OneSLicenseHub.
/// </summary>
public static partial class LicensePageParser
{
    public static List<LicenseRecord> ParseSlk(string html)
    {
        var list = new List<LicenseRecord>();
        foreach (Match serie in SerieBlockRegex().Matches(html))
        {
            string series = serie.Groups[1].Value.Trim();
            bool serieDisabled = serie.Groups[2].Value.Contains("disabled", StringComparison.OrdinalIgnoreCase);
            string product = WebUtility.HtmlDecode(serie.Groups[3].Value.Trim());
            string block = serie.Groups[0].Value;
            var connections = ExtractSlkConnections(block);

            var licenceMatches = LicenceItemRegex().Matches(block);
            int remainingConnections = !serieDisabled ? connections.Count : 0;

            // Один <li class="licence ..."> на ключ; любое поле может отсутствовать (у истёкших нет рег. номера и КПП).
            for (int i = 0; i < licenceMatches.Count; i++)
            {
                var licence = licenceMatches[i];
                string classes = licence.Groups[1].Value;
                string body = licence.Groups[3].Value;
                string keyType = Capture(KeyTypeRegex(), body);
                string inn = Digits(Capture(ItnRegex(), body));
                string kpp = Digits(Capture(IecRegex(), body));
                var capacity = CapacityRegex().Match(keyType);
                int total = capacity.Success && int.TryParse(capacity.Groups[1].Value, out int cap) ? cap
                    : keyType.Contains("сервер", StringComparison.OrdinalIgnoreCase) ? 1
                    : 1;
                bool active = !serieDisabled && !classes.Contains("disabled", StringComparison.OrdinalIgnoreCase);

                // Распределяем подключения серии по лицензиям (чтобы не задваивать общий пул серии)
                int inUse = 0;
                if (active)
                {
                    bool isLast = (i == licenceMatches.Count - 1);
                    inUse = isLast ? remainingConnections : Math.Min(total, remainingConnections);
                    remainingConnections = Math.Max(0, remainingConnections - inUse);
                }

                list.Add(new LicenseRecord
                {
                    Source = LicenseSource.Slk,
                    Product = product,
                    Series = series,
                    KeyId = licence.Groups[2].Value.Trim(),
                    RegNumber = Capture(RegNoRegex(), body),
                    LicenseType = string.IsNullOrWhiteSpace(keyType)
                        ? (classes.Contains("virtual", StringComparison.OrdinalIgnoreCase) ? "Программная лицензия" : "Аппаратный ключ")
                        : keyType,
                    Total = total,
                    InUse = inUse,
                    Active = active,
                    Status = Capture(StatusRegex(), body),
                    Medium = classes.Contains("virtual", StringComparison.OrdinalIgnoreCase) ? "Программная" : "Аппаратная",
                    Organization = string.Join(" / ", new[] { inn.Length > 0 ? $"ИНН {inn}" : "", kpp.Length > 0 ? $"КПП {kpp}" : "" }.Where(x => x.Length > 0)),
                    // Подключения СЛК показывает по серии целиком, а не по ключу.
                    Clients = active ? connections : [],
                });
            }
        }
        return list;
    }

    public static List<LicenseRecord> ParseGuardant(string html)
    {
        var code = GuardantCodeRegex().Match(html);
        string product = !code.Success ? "Guardant Net"
            : code.Groups[1].Value.Contains("YUVERS", StringComparison.OrdinalIgnoreCase) ? "Ювелирсофт (YUVERS+)"
            : $"Guardant ({code.Groups[1].Value.Trim()})";

        var list = new List<LicenseRecord>();
        foreach (Match dongle in GuardantDongleRegex().Matches(html))
        {
            var resource = GuardantResourceRegex().Match(dongle.Groups[2].Value);
            var clients = GuardantClientRegex().Matches(dongle.Value).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value.Trim())).ToList();
            int? total = resource.Success && int.TryParse(resource.Groups[2].Value, out int tot) && tot > 0 ? tot : null;
            int used = resource.Success && int.TryParse(resource.Groups[1].Value, out int u) && u >= 0 ? u : 0;
            int inUse = Math.Max(clients.Count, used);
            if (total.HasValue && inUse > total.Value && clients.Count <= total.Value)
            {
                inUse = total.Value;
            }

            list.Add(new LicenseRecord
            {
                Source = LicenseSource.Guardant,
                Product = product,
                KeyId = dongle.Groups[1].Value.Trim(),
                LicenseType = "Сетевой ключ Guardant",
                Total = total,
                InUse = inUse,
                Medium = "Аппаратная",
                Clients = clients,
            });
        }
        return list;
    }

    public static List<LicenseRecord> ParseSentinel(string html)
    {
        var list = new List<LicenseRecord>();
        // Фича — плоский JSON-объект; поля читаются внутри объекта, чтобы не смешивались соседние фичи.
        foreach (Match block in SentinelObjectRegex().Matches(html))
        {
            string obj = block.Value;
            string vendor = JsonField(obj, "ven");
            string haspId = JsonField(obj, "haspid");
            string fid = JsonField(obj, "fid");
            string name = JsonField(obj, "fn");
            string type = JsonField(obj, "typ");
            if (haspId.Length == 0 || fid.Length == 0 || (name.Length == 0 && fid == "0"))
            {
                continue;
            }

            bool dalion = name.Equals("Format", StringComparison.OrdinalIgnoreCase) || vendor.Equals("DWRDA", StringComparison.OrdinalIgnoreCase);
            int? total = int.TryParse(JsonField(obj, "logl"), out int limit) && limit > 0 ? limit : null;
            int inUse = int.TryParse(JsonField(obj, "logc"), out int logins) && logins >= 0 ? logins : 0;

            list.Add(new LicenseRecord
            {
                Source = LicenseSource.Sentinel,
                Product = dalion ? "Далион (Format)" : name.Length > 0 ? name : $"HASP, фича {fid}",
                KeyId = haspId,
                Series = fid,
                LicenseType = type,
                Total = total,
                InUse = inUse,
                // HASP-SL-* — программная лицензия, HASP-HL / HASP4 — аппаратный ключ.
                Medium = type.Contains("-SL", StringComparison.OrdinalIgnoreCase) || type.StartsWith("SL", StringComparison.OrdinalIgnoreCase)
                    ? "Программная" : "Аппаратная",
                Status = JsonField(obj, "isloc") is "0" ? "Ключ на другом сервере" : "",
            });
        }
        return list;
    }

    private static List<string> ExtractSlkConnections(string html) =>
        SlkConnectionRegex().Matches(html)
            .Select(m => $"{m.Groups[1].Value.Trim()} ({m.Groups[2].Value.Trim()}) — {WebUtility.HtmlDecode(m.Groups[3].Value.Trim())}")
            .ToList();

    private static string Capture(Regex regex, string text)
    {
        var m = regex.Match(text);
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
    }

    private static string Digits(string text) => new(text.Where(char.IsDigit).ToArray());

    private static string JsonField(string jsonObject, string name)
    {
        var m = Regex.Match(jsonObject, $@"""{Regex.Escape(name)}""\s*:\s*""([^""]*)""");
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    [GeneratedRegex(@"<li\s+id=""([A-Z0-9]+)""\s+class=""serie\s+li([^""]*)""[^>]*>.*?<h2><span class=""serie-keyid"">[^<]*</span>\s*([^<]+)</h2>(.*?)</li>\s*</ul>\s*</div>\s*</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex SerieBlockRegex();

    [GeneratedRegex(@"<li class=""licen[sc]e\b([^""]*)""\s+id=""(\d+)""[^>]*>(.*?)(?=<li class=""licen[sc]e\b|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex LicenceItemRegex();

    [GeneratedRegex(@"licen[sc]e-regno"">\((?:рег\.№\s*)?([^)]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex RegNoRegex();

    [GeneratedRegex(@"licen[sc]e-keytype"">([^<]+)<", RegexOptions.IgnoreCase)]
    private static partial Regex KeyTypeRegex();

    [GeneratedRegex(@"licen[sc]e-itn"">([^<]+)<", RegexOptions.IgnoreCase)]
    private static partial Regex ItnRegex();

    [GeneratedRegex(@"licen[sc]e-iec"">([^<]+)<", RegexOptions.IgnoreCase)]
    private static partial Regex IecRegex();

    [GeneratedRegex(@"licen[sc]e-status[^""]*"">([^<]+)<", RegexOptions.IgnoreCase)]
    private static partial Regex StatusRegex();

    [GeneratedRegex(@"(\d+)\s*(?:лиц|мест|польз|раб)", RegexOptions.IgnoreCase)]
    private static partial Regex CapacityRegex();

    [GeneratedRegex(@"<div class=""tooltiped""><a[^>]*>\\\\([^<]+)</a>.*?\((\d+\.\d+\.\d+\.\d+)\)</div><div>([^<]+)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex SlkConnectionRegex();

    [GeneratedRegex(@"objparams\.htm\?code=\d+""[^>]*>([^<]+)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex GuardantCodeRegex();

    // Блок ключа заканчивается на следующем заголовке ключа (значок usbdong.gif или nousbdon.gif, когда места заняты).
    [GeneratedRegex(@"objparams\.htm\?dongle_id=\d+""[^>]*>Guardant[^<(]*\((0x[0-9A-Fa-f]+)\)</a>.*?Общий ресурс ключа\s*\(([^)]+)\)(.*?)(?=objparams\.htm\?dongle_id=\d+""[^>]*>Guardant|</body>|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex GuardantDongleRegex();

    [GeneratedRegex(@"(\d+)/(\d+)")]
    private static partial Regex GuardantResourceRegex();

    [GeneratedRegex(@"objparams\.htm\?lic_id=\d+""[^>]*>([^<]+)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex GuardantClientRegex();

    [GeneratedRegex(@"\{[^{}]*""haspid""[^{}]*\}", RegexOptions.Singleline)]
    private static partial Regex SentinelObjectRegex();
}
