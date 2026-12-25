using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TripFundPro.IntegrationTests.Infrastructure;

/// <summary>HTTP helpers that use the API's JSON conventions (camelCase, string enums) and fail with the response body.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response, HttpStatusCode? expected = null)
    {
        await response.ExpectAsync(expected ?? (response.IsSuccessStatusCode ? response.StatusCode : HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<T>(Options))!;
    }

    public static async Task ExpectAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode == expected) return;
        var body = await response.Content.ReadAsStringAsync();
        Assert.Fail($"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery} returned " +
                    $"{(int)response.StatusCode} {response.StatusCode}, expected {(int)expected} {expected}.\n{body}");
    }

    public static async Task<T> GetJsonAsync<T>(this HttpClient client, string url) =>
        await (await client.GetAsync(url)).ReadAsync<T>();

    public static async Task<T> PostJsonAsync<T>(this HttpClient client, string url, object? body = null) =>
        await (await client.PostAsJsonAsync(url, body ?? new { }, Options)).ReadAsync<T>();

    public static async Task<T> PutJsonAsync<T>(this HttpClient client, string url, object body) =>
        await (await client.PutAsJsonAsync(url, body, Options)).ReadAsync<T>();

    public static Task<HttpResponseMessage> PostRawAsync(this HttpClient client, string url, object? body = null) =>
        client.PostAsJsonAsync(url, body ?? new { }, Options);

    public static Task<HttpResponseMessage> PutRawAsync(this HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, Options);

    public static async Task<JsonElement> GetElementAsync(this HttpClient client, string url) =>
        await (await client.GetAsync(url)).ReadAsync<JsonElement>();
}
