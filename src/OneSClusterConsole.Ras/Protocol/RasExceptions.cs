namespace OneSClusterConsole.Ras.Protocol;

/// <summary>Нарушение формата протокола: неожиданный пакет, обрыв данных, неизвестный тип.</summary>
public class RasProtocolException : Exception
{
    public RasProtocolException(string message) : base(message) { }

    public RasProtocolException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Ошибка, которую вернул сам сервер RAS/кластер (исключение на стороне 1С).</summary>
public class RasServerException : Exception
{
    public RasServerException(string message, string? serviceId = null, string? causeMessage = null)
        : base(string.IsNullOrWhiteSpace(causeMessage) || causeMessage == message ? message : $"{message} ({causeMessage})")
    {
        ServiceId = serviceId;
        ServerMessage = message;
        CauseMessage = causeMessage;
    }

    public string? ServiceId { get; }

    public string ServerMessage { get; }

    public string? CauseMessage { get; }

    /// <summary>Сервер отказал из-за отсутствия или неверных учётных данных администратора.</summary>
    public bool IsAuthenticationError =>
        ContainsAny(Message, "Администратор кластера не аутентифицирован", "Недостаточно прав", "not authenticated",
            "Неправильное имя или пароль", "Insufficient rights", "Нарушение прав доступа", "администратора информационной базы");

    public bool HasActiveInfobaseConnections =>
        ContainsAny(Message, "непустой список соединений", "non-empty list of connections", "nonempty list of connections");

    private static bool ContainsAny(string text, params string[] fragments)
    {
        foreach (var fragment in fragments)
        {
            if (text.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
