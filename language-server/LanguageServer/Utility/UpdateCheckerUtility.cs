using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UnturnedDat.Data.Spec;

namespace UnturnedDat.LanguageServer.Utility;

internal static class UpdateCheckerUtility
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<Version?> CheckForUpdatesAsync(ILogger logger, CancellationToken token = default)
    {
        Version? currentVersion = Assembly.GetExecutingAssembly().GetName().Version;

        const string url = "https://api.github.com/repos/" + GitHubSpecificationFileProvider.ThisProjectRepository + "/releases/latest";

        // ReSharper disable once ShortLivedHttpClient (only happens once its ok)
        using HttpClient httpClient = new HttpClient();
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Accept", "application/json;charset=utf-8");
        request.Headers.Add("User-Agent", $"{GitHubSpecificationFileProvider.ThisProjectRepository} ({Assembly.GetExecutingAssembly().GetName().Version!.ToString(3)})"); // required for GitHub
        request.Version = HttpVersion.Version20;
        using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

        switch (response.StatusCode)
        {
            // no releases
            case HttpStatusCode.NotFound:
                logger.LogWarning("There are no releases on GitHub, unable to check for updates.");
                return null;

            case HttpStatusCode.OK:
            {
                using JsonDocument jsonDocument = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    MaxDepth = 4,
                    AllowTrailingCommas = true,
                    AllowDuplicateProperties = true
                }, token);

                if (jsonDocument.RootElement.ValueKind == JsonValueKind.Object
                    && jsonDocument.RootElement.TryGetProperty("tag_name"u8, out JsonElement tagNameElement)
                    && tagNameElement.ValueKind == JsonValueKind.String)
                {
                    ReadOnlySpan<char> tag = tagNameElement.GetString()!;
                    if (tag.StartsWith('v'))
                        tag = tag[1..];

                    int preStart = tag.IndexOf('-');
                    if (preStart > 0) // separate prerelease (v1.0.0-alpha01) (shouldn't really happen but just in case)
                        tag = tag[..preStart];

                    if (Version.TryParse(tag, out Version? version))
                    {
                        logger.LogInformation("Identified latest release on GitHub: {0}.", version);
                        if (currentVersion == null || currentVersion < version)
                        {
                            return version;
                        }
                    }
                    else
                    {
                        logger.LogWarning("Latest release on GitHub is in an invalid format: {0}.", tagNameElement.GetString()!);
                    }
                }
                else
                {
                    logger.LogWarning("Unable to find \"tag_name\" in latest release on GitHub.");
                }

                break;
            }

            default:
                logger.LogWarning("Unable to check for updates, received status code {0} from GitHub. Used URL: \"{1}\". {2}", (int)response.StatusCode, url, response.ReasonPhrase);
                break;
        }

        return null;
    }
}
