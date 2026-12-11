// Originally used for BoneLib
// https://github.com/yowchap/BoneLib/blob/main/BoneLib/BoneLibUpdater/Updater.cs

using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LabFusionUpdater;

public static class Updater
{
    public enum ExitResult
    {
        Success = 0,
        UpToDate = 1,
        Error = 2
    }

    public const string ReleasesApi = "https://api.github.com/repos/LoafyHehe/BetterFusion/releases";

    public const string ModName = "BetterFusion";
    public const string AssemblyExtension = ".dll";

    public const string ModFileName = ModName + AssemblyExtension;

    public const string AcceptHeaderName = "Accept";
    public const string AcceptHeaderValue = "application/vnd.github.v3.raw";

    public const string UserAgentHeaderName = "User-Agent";
    public const string UserAgentHeaderValue = "BetterFusionUpdater";

    public static void UpdateMod()
    {
        var localVersion = new Version(0, 0, 0);

        if (File.Exists(FusionUpdaterPlugin.ModAssemblyPath))
        {
            AssemblyName localAssemblyInfo = AssemblyName.GetAssemblyName(FusionUpdaterPlugin.ModAssemblyPath);
            int major = Math.Max(0, localAssemblyInfo.Version.Major);
            int minor = Math.Max(0, localAssemblyInfo.Version.Minor);
            int build = Math.Max(0, localAssemblyInfo.Version.Build);

            localVersion = new Version(major, minor, build);
            FusionUpdaterPlugin.Logger.Msg($"{FusionUpdaterPlugin.ModName}{FusionUpdaterPlugin.FileExtension} found in Mods folder. Version: {localVersion}");
        }

        try
        {
            var result = DownloadMod(localVersion, FusionUpdaterPlugin.ModAssemblyPath);

            switch (result)
            {
                case ExitResult.Success:
                    FusionUpdaterPlugin.Instance.LoggerInstance.Msg($"{FusionUpdaterPlugin.ModName}{FusionUpdaterPlugin.FileExtension} updated successfully!");
                    break;
                case ExitResult.UpToDate:
                    FusionUpdaterPlugin.Instance.LoggerInstance.Msg($"{FusionUpdaterPlugin.ModName}{FusionUpdaterPlugin.FileExtension} is already up to date.");
                    break;
                case ExitResult.Error:
                    FusionUpdaterPlugin.Instance.LoggerInstance.Error($"{FusionUpdaterPlugin.ModName}{FusionUpdaterPlugin.FileExtension} failed to update!");
                    break;
            }
        }
        catch (Exception e)
        {
            FusionUpdaterPlugin.Logger.Error($"Exception caught while running {FusionUpdaterPlugin.ModName} updater!");
            FusionUpdaterPlugin.Logger.Error(e.ToString());
        }
    }

    private static ExitResult DownloadMod(Version currentVersion, string modAssemblyPath)
    {
        var handler = new HttpClientHandler
        {
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };

        using HttpClient request = new(handler);
        request.Timeout = TimeSpan.FromSeconds(20);
        request.DefaultRequestHeaders.Add(AcceptHeaderName, AcceptHeaderValue);
        request.DefaultRequestHeaders.Add(UserAgentHeaderName, UserAgentHeaderValue);

        try
        {
            using var response = request.Send(new HttpRequestMessage(HttpMethod.Get, ReleasesApi));
            response.EnsureSuccessStatusCode();

            using var reader = new StreamReader(response.Content.ReadAsStream(), Encoding.UTF8);
            string fileContent = reader.ReadToEnd();

            JsonArray releases = JsonSerializer.Deserialize<JsonNode>(fileContent)?.AsArray();
            if (releases is null || releases.Count == 0)
            {
                Console.WriteLine($"No releases found for {ModName} in LoafyHehe/BetterFusion.");
                return ExitResult.Error;
            }

            var latestVersion = new Version(0, 0, 0);
            JsonNode latestRelease = null;

            foreach (var release in releases)
            {
                string rawTag = release?["tag_name"]?.ToString();
                if (TryParseReleaseVersion(rawTag, out Version parsedVersion) && parsedVersion >= latestVersion)
                {
                    latestVersion = parsedVersion;
                    latestRelease = release;
                }
            }

            if (latestRelease is null)
            {
                Console.WriteLine($"Could not parse any release version tags for {ModName}.");
                return ExitResult.Error;
            }

            Console.WriteLine($"Latest version of {ModName} is {latestVersion}.");

            if (latestVersion <= currentVersion)
            {
                return ExitResult.UpToDate;
            }

            JsonArray assets = latestRelease["assets"]?.AsArray();
            if (assets is null)
            {
                Console.WriteLine("Latest release has no downloadable assets.");
                return ExitResult.Error;
            }

            Console.WriteLine("Downloading latest version...");

            foreach (var asset in assets)
            {
                string assetName = asset?["name"]?.ToString();
                if (string.Equals(assetName, ModFileName, StringComparison.OrdinalIgnoreCase))
                {
                    string downloadUrl = asset?["browser_download_url"]?.ToString();
                    if (string.IsNullOrWhiteSpace(downloadUrl))
                    {
                        continue;
                    }

                    using var downloadResponse = request.Send(new HttpRequestMessage(HttpMethod.Get, downloadUrl));
                    downloadResponse.EnsureSuccessStatusCode();

                    string directory = Path.GetDirectoryName(modAssemblyPath);
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    string tempPath = modAssemblyPath + ".download";
                    using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                    {
                        downloadResponse.Content.ReadAsStream().CopyTo(fileStream);
                    }

                    try
                    {
                        File.Move(tempPath, modAssemblyPath, overwrite: true);
                    }
                    catch (IOException)
                    {
                        // If the DLL is already locked by the game process, stage it for next boot
                        string pendingPath = modAssemblyPath + ".pending";
                        File.Move(tempPath, pendingPath, overwrite: true);
                        Console.WriteLine($"{ModFileName} is currently in use; staged update at {pendingPath} for next launch.");
                    }

                    return ExitResult.Success;
                }
            }

            Console.WriteLine($"Asset '{ModFileName}' was not found in the latest release.");
            return ExitResult.Error;
        }
        catch (Exception e)
        {
            Console.WriteLine($"Exception caught while running {ModName} updater!");
            Console.WriteLine(e.ToString());

            return ExitResult.Error;
        }
    }

    private static bool TryParseReleaseVersion(string rawTag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return false;
        }

        string cleaned = rawTag.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[1..];
        }

        // Strip pre-release suffixes like "-beta.1" or build metadata "+exp"
        int dashIndex = cleaned.IndexOfAny(new[] { '-', '+' });
        if (dashIndex >= 0)
        {
            cleaned = cleaned[..dashIndex];
        }

        return Version.TryParse(cleaned, out version);
    }
}
