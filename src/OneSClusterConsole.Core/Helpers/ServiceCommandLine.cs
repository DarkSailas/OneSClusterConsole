using System.Text;
using System.Text.RegularExpressions;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Helpers;

/// <summary>Разбор командной строки служб ragent, ras и crserver (Win32_Service.PathName).</summary>
public static partial class ServiceCommandLine
{
    [GeneratedRegex(@"[\\/](\d+\.\d+\.\d+\.\d+)[\\/]")]
    private static partial Regex PlatformVersionRegex();

    [GeneratedRegex(@"^[\w.\-]+:\d{1,5}$")]
    private static partial Regex HostPortRegex();

    /// <summary>Вид службы по исполняемому файлу; null — не служба 1С.</summary>
    public static OneSServiceKind? KindOf(string pathName)
    {
        var tokens = SplitCommandLine(pathName);
        if (tokens.Count == 0)
        {
            return null;
        }
        return Path.GetFileName(tokens[0]).ToLowerInvariant() switch
        {
            "ragent.exe" => OneSServiceKind.Agent,
            "ras.exe" => OneSServiceKind.Ras,
            "crserver.exe" => OneSServiceKind.Crserver,
            _ => null,
        };
    }

    /// <summary>Разрядность платформы по каталогу установки: 32-битная 1С на 64-битной Windows ставится в Program Files (x86).</summary>
    public static string BitnessOf(string executable)
    {
        if (executable.Contains(@"\Program Files (x86)\", StringComparison.OrdinalIgnoreCase))
        {
            return "x86";
        }
        return executable.Contains(@"\Program Files\", StringComparison.OrdinalIgnoreCase) ? "x64" : "";
    }

    /// <summary>Заполняет параметры службы из командной строки; для не заданных ключей — значения платформы по умолчанию.</summary>
    public static OneSWindowsService Describe(OneSWindowsService service, OneSServiceKind kind, string pathName)
    {
        var tokens = SplitCommandLine(pathName);
        var options = ParseOptions(tokens);
        var version = PlatformVersionRegex().Match(tokens.Count > 0 ? tokens[0] : "");

        var result = service with
        {
            Kind = kind,
            CommandLine = pathName,
            PlatformVersion = version.Success ? version.Groups[1].Value : "",
            Bitness = BitnessOf(tokens.Count > 0 ? tokens[0] : ""),
            Directory = options.GetValueOrDefault("d", ""),
        };

        return kind switch
        {
            OneSServiceKind.Agent => result with
            {
                Port = PortOf(options, "port") ?? 1540,
                RegPort = PortOf(options, "regport") ?? 1541,
                PortRange = options.GetValueOrDefault("range", "1560:1591"),
            },
            OneSServiceKind.Ras => result with
            {
                Port = PortOf(options, "port") ?? 1545,
                AgentAddress = tokens.Skip(1).LastOrDefault(t => HostPortRegex().IsMatch(t)) ?? "localhost:1540",
            },
            _ => result with { Port = PortOf(options, "port") ?? 1542 },
        };
    }

    /// <summary>Ключи вида -name value, --name value, --name=value (регистр ключа не важен).</summary>
    private static Dictionary<string, string> ParseOptions(List<string> tokens)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < tokens.Count; i++)
        {
            string token = tokens[i];
            if (token.Length < 2 || token[0] != '-')
            {
                continue;
            }
            string name = token.TrimStart('-');
            int eq = name.IndexOf('=');
            if (eq >= 0)
            {
                options[name[..eq]] = name[(eq + 1)..];
            }
            else if (i + 1 < tokens.Count && !tokens[i + 1].StartsWith('-'))
            {
                options[name] = tokens[++i];
            }
            else
            {
                options[name] = "";
            }
        }
        return options;
    }

    private static int? PortOf(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) && int.TryParse(value, out int port) && port is > 0 and <= 65535 ? port : null;

    /// <summary>
    /// Исполняемый файл и аргументы. Путь без кавычек с пробелами (служба, созданная через sc create вручную)
    /// Windows запускает по первому «.exe», так же разбирается и здесь.
    /// </summary>
    internal static List<string> SplitCommandLine(string commandLine)
    {
        var tokens = Tokenize(commandLine);
        if (tokens.Count == 0 || tokens[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || commandLine.TrimStart().StartsWith('"'))
        {
            return tokens;
        }
        int index = commandLine.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        while (index >= 0 && index + 4 < commandLine.Length && !char.IsWhiteSpace(commandLine[index + 4]))
        {
            index = commandLine.IndexOf(".exe", index + 4, StringComparison.OrdinalIgnoreCase);
        }
        if (index < 0)
        {
            return tokens;
        }
        var result = new List<string> { commandLine[..(index + 4)].Trim() };
        result.AddRange(Tokenize(commandLine[(index + 4)..]));
        return result;
    }

    /// <summary>Разбиение по пробелам с учётом кавычек (как в командной строке Windows, без экранирования).</summary>
    internal static List<string> Tokenize(string commandLine)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, any = false;
        foreach (char ch in commandLine)
        {
            if (ch == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (any)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(ch);
                any = true;
            }
        }
        if (any)
        {
            tokens.Add(current.ToString());
        }
        return tokens;
    }
}
