using System.Net.Http.Headers;
using System.Net.Http.Json;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;

namespace RooyanEventHandler.Bot.Admin.ApiClient;

/// <summary>DTO for client bot username response.</summary>
public sealed record ClientBotDto(string BotUsername);

/// <summary>Thin typed wrapper over the central backend REST API.
/// Every call carries the tenant credential pair plus the ACTING Telegram user
/// identity so the server can authorize server-side (spec §4/§23).
/// </summary>
public sealed class AdminApi(HttpClient http, IConfigurationHolder config)
{
    /// <summary>Sets tenant headers then issues a GET.</summary>
    /// <typeparam name="T">Expected response type.</typeparam>
    /// <param name="url">Relative API url.</param>
    /// <param name="actorTelegramId">Acting user id (0 = service-level).</param>
    /// <param name="isAdmin">Whether to claim an admin actor (server verifies).</param>
    public Task<T?> GetAsync<T>(string url, long actorTelegramId = 0, bool isAdmin = false) =>
        SendAsync<T>(() => BuildRequest(HttpMethod.Get, url, actorTelegramId, isAdmin));

    /// <summary>Sets tenant headers then issues a POST with a JSON body.</summary>
    /// <typeparam name="T">Expected response type.</typeparam>
    /// <param name="url">Relative API url.</param>
    /// <param name="body">Request payload.</param>
    /// <param name="actorTelegramId">Acting user id.</param>
    /// <param name="isAdmin">Admin actor flag.</param>
    public Task<T?> PostAsync<T>(string url, object body, long actorTelegramId = 0, bool isAdmin = false) =>
        SendAsync<T>(() =>
        {
            var request = BuildRequest(HttpMethod.Post, url, actorTelegramId, isAdmin);
            request.Content = JsonContent.Create(body);
            return request;
        });

    /// <summary>Issues a DELETE with tenant headers.</summary>
    /// <param name="url">Relative API url.</param>
    /// <param name="actorTelegramId">Acting user id.</param>
    /// <param name="isAdmin">Admin actor flag.</param>
    public Task DeleteAsync(string url, long actorTelegramId = 0, bool isAdmin = false) =>
        SendAsync<object>(() => BuildRequest(HttpMethod.Delete, url, actorTelegramId, isAdmin));

    /// <summary>Issues a PATCH with tenant headers and a JSON body.</summary>
    /// <param name="url">Relative API url.</param>
    /// <param name="body">Request payload.</param>
    /// <param name="actorTelegramId">Acting user id.</param>
    /// <param name="isAdmin">Admin actor flag.</param>
    public Task<T?> PatchAsync<T>(string url, object body, long actorTelegramId = 0, bool isAdmin = false) =>
        SendAsync<T>(() =>
        {
            var request = BuildRequest(HttpMethod.Patch, url, actorTelegramId, isAdmin);
            request.Content = JsonContent.Create(body);
            return request;
        });

    /// <summary>Downloads raw file bytes from the backend (e.g. receipt images).</summary>
    public async Task<byte[]?> GetFileBytesAsync(string url, long actorTelegramId = 0, bool isAdmin = false)
    {
        var request = BuildRequest(HttpMethod.Get, url, actorTelegramId, isAdmin);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadAsByteArrayAsync();
    }

    /// <summary>Gets the paired client bot username from the backend.</summary>
    public async Task<string?> GetClientBotUsernameAsync()
    {
        try
        {
            var result = await GetAsync<ClientBotDto>("api/bots/me/client-bot", actorTelegramId: 0, isAdmin: true);
            return result?.BotUsername;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Uploads photo bytes to client bot via backend and returns client bot's file_id.</summary>
    public async Task<string?> UploadPhotoForClientBotAsync(byte[] photoBytes, long actorTelegramId)
    {
        var request = BuildRequest(HttpMethod.Post, "api/events/upload-photo-for-client-bot", actorTelegramId, isAdmin: true);
        request.Content = new ByteArrayContent(photoBytes);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");

        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;

        var result = await response.Content.ReadFromJsonAsync<UploadPhotoResponse>();
        return result?.FileId;
    }

    private sealed record UploadPhotoResponse(string FileId);

    private HttpRequestMessage BuildRequest(HttpMethod method, string url, long actorTelegramId, bool isAdmin)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Client-Id", config.ClientId);
        request.Headers.Add("X-Client-Secret", config.ClientSecret);
        if (actorTelegramId != 0)
        {
            request.Headers.Add("X-Actor-Telegram-Id", actorTelegramId.ToString());
            request.Headers.Add("X-Actor-Type", isAdmin ? "BotAdmin" : "BotUser");
        }
        return request;
    }

    private async Task<T?> SendAsync<T>(Func<HttpRequestMessage> factory)
    {
        var request = await Task.Run(factory);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            var sentClientId = request.Headers.TryGetValues("X-Client-Id", out var ids) ? ids.First() : "<none>";
            var sentActor = request.Headers.TryGetValues("X-Actor-Telegram-Id", out var actors) ? actors.First() : "<none>";
            throw new AdminApiException(
                (int)response.StatusCode,
                $"{request.Method} {request.RequestUri} | client={sentClientId} actor={sentActor} | body={body}");
        }

        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return default;
        }

        return await response.Content.ReadFromJsonAsync<T>();
    }
}

/// <summary>Raised when the backend answers non-success; carries the envelope body.</summary>
public sealed class AdminApiException(int status, string body) : Exception($"API {status}: {body}")
{
    /// <summary>HTTP status returned by the backend.</summary>
    public int Status { get; } = status;

    /// <summary>Raw error-envelope payload.</summary>
    public string Body { get; } = body;
}

/// <summary>Supplies this deployment's credential pair from configuration.</summary>
public interface IConfigurationHolder
{
    /// <summary>Bot credential ClientId.</summary>
    string ClientId { get; }

    /// <summary>Bot credential plaintext secret.</summary>
    string ClientSecret { get; }

    /// <summary>Bot @username WITHOUT the @ — used to build deep links.</summary>
    string BotUsername { get; }
}

/// <summary>Configuration-backed implementation of <see cref="IConfigurationHolder"/>.</summary>
public sealed class ConfigHolder(Microsoft.Extensions.Configuration.IConfiguration configuration) : IConfigurationHolder
{
    /// <inheritdoc />
    public string ClientId => configuration["Backend:ClientId"] ?? throw new InvalidOperationException("Backend:ClientId missing");

    /// <inheritdoc />
    public string ClientSecret => configuration["Backend:ClientSecret"] ?? throw new InvalidOperationException("Backend:ClientSecret missing");

    /// <inheritdoc />
    public string BotUsername => (configuration["Telegram:BotUsername"] ?? string.Empty).TrimStart('@');
}




