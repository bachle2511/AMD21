using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace PollSurvey.IntegrationTests;

// Shared by the upload tests and the poll tests that attach uploaded images to options.
internal static class TestImages
{
    // A valid 1x1 PNG.
    public static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    public static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client, byte[] bytes, string fileName, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        return await client.PostAsync("/api/polls/images", form);
    }

    // Uploads the sample PNG and returns the image path the API gives back.
    public static async Task<string> UploadPngAsync(HttpClient client)
    {
        using var response = await UploadAsync(client, TinyPng, "option.png", "image/png");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("url").GetString()!;
    }
}

public sealed class ImageUploadTests(FrontendCompatibilityApiFactory factory)
    : IClassFixture<FrontendCompatibilityApiFactory>
{
    private static readonly byte[] TinyPng = TestImages.TinyPng;

    [Fact]
    public async Task UploadedImageCanBeDownloadedAndUsedByAPoll()
    {
        using var creator = factory.NewSession();
        using var upload = await UploadAsync(creator, TinyPng, "logo.png", "image/png");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var url = (await ReadAsync(upload)).GetProperty("url").GetString()!;
        Assert.StartsWith("/api/polls/images/", url);

        using var download = await creator.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/png", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TinyPng, await download.Content.ReadAsByteArrayAsync());

        using var createdResponse = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "Which logo do you prefer?",
            questionType = "MultipleChoice",
            options = new[] { "Uploaded", "No image" },
            optionImages = new string?[] { url, null },
            expiresInMinutes = (int?)null,
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var code = (await ReadAsync(createdResponse)).GetProperty("code").GetString()!;

        using var detailResponse = await creator.GetAsync($"/api/polls/{code}");
        var images = (await ReadAsync(detailResponse)).GetProperty("optionImages");
        Assert.Equal(url, images[0].GetString());
        Assert.Equal(JsonValueKind.Null, images[1].ValueKind);
    }

    [Fact]
    public async Task FilesThatAreNotImagesAreRejectedEvenWithAnImageName()
    {
        using var creator = factory.NewSession();
        using var upload = await UploadAsync(creator, "not really a picture"u8.ToArray(), "fake.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
    }

    [Fact]
    public async Task ImagesLargerThanOneMegabyteAreRejected()
    {
        var tooLarge = new byte[1024 * 1024 + 1];
        TinyPng.CopyTo(tooLarge, 0);

        using var creator = factory.NewSession();
        using var upload = await UploadAsync(creator, tooLarge, "big.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
    }

    [Fact]
    public async Task UnknownImageReturnsNotFound()
    {
        using var client = factory.NewSession();
        using var response = await client.GetAsync($"/api/polls/images/{Guid.NewGuid():D}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static Task<HttpResponseMessage> UploadAsync(
        HttpClient client, byte[] bytes, string fileName, string contentType) =>
        TestImages.UploadAsync(client, bytes, fileName, contentType);

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>();
}
