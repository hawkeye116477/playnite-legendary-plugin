using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace CommonPlugin
{
    internal static class ProcessStarterExtensions
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static void AddCommandToLog(ProcessStartInfo command, Dictionary<string, string> environmentVariables = null)
        {
            var allEnvironmentVariables = "";
            var sensitiveValues = new HashSet<string> { "secret", "password", "token", "user" };

            if (environmentVariables?.Count > 0)
            {
                foreach (var env in environmentVariables)
                {
                    if (sensitiveValues.Any(s => env.Key!.Contains(s, StringComparison.OrdinalIgnoreCase)))
                    {
                        allEnvironmentVariables += $"{env.Key}=*** ";
                    }
                    else
                    {
                        allEnvironmentVariables += $"{env.Key}={env.Value} ";
                    }
                }
            }

            var tokens = (command.Arguments ?? "").Split(' ').ToList();
            for (int i = 0; i < tokens.Count - 1; i++)
            {
                string current = tokens[i];
                string next = tokens[i + 1];

                if ((current.StartsWith("--") || current.StartsWith("-"))
                    && sensitiveValues.Any(s => current.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    tokens[i + 1] = "***";
                }
            }
            var safeArguments = string.Join(" ", tokens);

            var debugLog = $"Executing command: {allEnvironmentVariables}{command.FileName} {safeArguments} ...";
            if (!command.WorkingDirectory.IsNullOrEmpty())
            {
                debugLog += $"\nWorking directory: {command.WorkingDirectory}) .";
            }

            if (!command.Verb.IsNullOrEmpty())
            {
                debugLog += $"\nVerb: {command.Verb} .";
            }

            logger.Debug(debugLog);
        }

        internal static Process StartProcess(ProcessStartInfo processStartInfo, Dictionary<string, string> environmentVariables = null)
        {
            AddCommandToLog(processStartInfo, environmentVariables);
            if (environmentVariables is { Count: > 0 })
            {
                processStartInfo.UseShellExecute = false;
                if (environmentVariables != null)
                {
                    foreach (var env in environmentVariables)
                    {
                        processStartInfo.Environment.Add(env);
                    }
                }
            }

            if (processStartInfo.WorkingDirectory.IsNullOrEmpty())
            {
                processStartInfo.WorkingDirectory = new FileInfo(processStartInfo.FileName).Directory?.FullName;
            }

            return Process.Start(processStartInfo);
        }
    }
}
