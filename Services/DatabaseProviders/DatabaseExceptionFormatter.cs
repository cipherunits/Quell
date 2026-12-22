using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace Quell.Services.DatabaseProviders;

/// <summary>
/// Formats nested database driver exceptions (e.g., TypeInitializationException,
/// AggregateException, SocketException) into clear diagnostics.
/// </summary>
public static class DatabaseExceptionFormatter
{
    public static string Format(Exception ex, DatabaseConnectionConfig? config = null)
    {
        if (ex == null) return "Unknown database error.";

        var messages = new List<string>();
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        Exception? current = ex;
        int depth = 0;

        while (current != null && depth < 6 && visited.Add(current))
        {
            if (current is AggregateException agg && agg.InnerExceptions.Count > 0 && agg.InnerExceptions[0] != null)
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

        return sb.ToString();
    }
}
