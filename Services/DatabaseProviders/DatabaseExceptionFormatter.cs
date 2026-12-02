using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace Quell.Services.DatabaseProviders;

/// <summary>
/// Formats nested database driver exceptions (e.g., TypeInitializationException,
/// AggregateException, SocketException) into clear diagnostics, including Android tips.
/// </summary>
public static class DatabaseExceptionFormatter
{
    public static string Format(Exception ex, DatabaseConnectionConfig? config = null)
    {
        if (ex == null) return "Unknown database error.";

        var messages = new List<string>();
        Exception? current = ex;
        int depth = 0;

        while (current != null && depth < 6)
        {
            if (current is AggregateException agg && agg.InnerExceptions.Count > 0)
            {
                current = agg.InnerExceptions[0];
                continue;
            }

            if (current is TargetInvocationException tie && tie.InnerException != null)
            {
                current = tie.InnerException;
                continue;
            }

            string msg = current.Message?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(msg))
            {
                if (messages.Count == 0 || !messages[^1].Contains(msg, StringComparison.OrdinalIgnoreCase))
                {
                    messages.Add(msg);
                }
            }

            current = current.InnerException;
            depth++;
        }

        var sb = new StringBuilder();
        sb.Append(messages.Count > 0 ? string.Join(" -> ", messages) : ex.GetType().Name);

        if (OperatingSystem.IsAndroid() && config != null && !string.IsNullOrWhiteSpace(config.Server))
        {
            string srv = config.Server.Trim();
            if (srv.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                srv.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                srv.Equals(".", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(" (Tip: On Android, 'localhost' refers to the phone itself. Enter your server's LAN IP or '10.0.2.2' in an emulator.)");
            }
        }

        return sb.ToString();
    }
}
