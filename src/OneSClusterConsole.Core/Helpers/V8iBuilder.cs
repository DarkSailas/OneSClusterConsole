using System.Text;

namespace OneSClusterConsole.Core.Helpers;

/// <summary>Формирует ярлык списка баз 1С (.v8i) для клиент-серверной базы.</summary>
public static class V8iBuilder
{
    private const int DefaultClusterPort = 1541;

    public static string Build(string infobaseName, string clusterHost, int clusterPort, Guid infobaseId)
    {
        string server = clusterPort is 0 or DefaultClusterPort ? clusterHost : $"{clusterHost}:{clusterPort}";
        var sb = new StringBuilder();
        sb.Append('[').Append(Sanitize(infobaseName)).Append("]\r\n");
        sb.Append("Connect=Srvr=\"").Append(Escape(server)).Append("\";Ref=\"").Append(Escape(infobaseName)).Append("\";\r\n");
        sb.Append("ID=").Append(infobaseId.ToString("D")).Append("\r\n");
        sb.Append("OrderInList=0\r\n");
        sb.Append("Folder=/\r\n");
        sb.Append("OrderInTree=0\r\n");
        sb.Append("External=0\r\n");
        sb.Append("ClientConnectionSpeed=Normal\r\n");
        sb.Append("App=Auto\r\n");
        sb.Append("WA=1\r\n");
        sb.Append("Version=8.3\r\n");
        return sb.ToString();
    }

    public static string FileName(string infobaseName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string safe = new(infobaseName.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return (string.IsNullOrWhiteSpace(safe) ? "infobase" : safe) + ".v8i";
    }

    // В строке подключения кавычка экранируется удвоением; переводы строк убираем, чтобы имя не добавило строк в файл.
    private static string Escape(string value) => value.Replace("\"", "\"\"").Replace('\r', ' ').Replace('\n', ' ');

    // Имя секции не может содержать квадратные скобки и переводы строк.
    private static string Sanitize(string value) => value.Replace('[', '(').Replace(']', ')').Replace('\r', ' ').Replace('\n', ' ');
}
