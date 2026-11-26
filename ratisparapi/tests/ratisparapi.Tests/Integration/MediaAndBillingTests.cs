using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ratisparapi.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class MediaAndBillingTests(ApiFactory api)
{
    [SqlServerFact]
    public async Task Upload_with_a_fake_image_signature_is_rejected()
    {
        var user = await api.CreateUserAsync("upl");
        var bytes = Encoding.ASCII.GetBytes("MZ this is actually an executable".PadRight(2000, 'x'));
        var create = await user.Client.PostAsJsonAsync("/api/v1/media/uploads",
            new { purpose = "ProfilePhoto", contentType = "image/jpeg", sizeBytes = bytes.Length, fileName = "photo.jpg" }, ApiFactory.Json);
        create.EnsureSuccessStatusCode();
        var uploadId = (await create.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json)).GetProperty("data").GetProperty("uploadId").GetGuid();

        (await user.Client.PutAsync($"/api/v1/media/uploads/{uploadId}/content", new ByteArrayContent(bytes))).EnsureSuccessStatusCode();
        var complete = await user.Client.PostAsync($"/api/v1/media/uploads/{uploadId}/complete", null);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, complete.StatusCode);
    }

    [SqlServerFact]
    public async Task Upload_larger_than_declared_or_allowed_is_rejected()
    {
        var user = await api.CreateUserAsync("big");
        var tooBig = await user.Client.PostAsJsonAsync("/api/v1/media/uploads",
            new { purpose = "ProfilePhoto", contentType = "image/jpeg", sizeBytes = 50L * 1024 * 1024 }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);

        var wrongType = await user.Client.PostAsJsonAsync("/api/v1/media/uploads",
            new { purpose = "ProfilePhoto", contentType = "application/x-msdownload", sizeBytes = 1000 }, ApiFactory.Json);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);

        var create = await user.Client.PostAsJsonAsync("/api/v1/media/uploads",
            new { purpose = "ProfilePhoto", contentType = "image/jpeg", sizeBytes = 100 }, ApiFactory.Json);
        var uploadId = (await create.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json)).GetProperty("data").GetProperty("uploadId").GetGuid();
        var overflow = await user.Client.PutAsync($"/api/v1/media/uploads/{uploadId}/content", new ByteArrayContent(new byte[500]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overflow.StatusCode);
    }

    [SqlServerFact]
    public async Task Other_users_cannot_access_someone_elses_unshared_media()
    {
        var owner = await api.CreateUserAsync("own");
        var stranger = await api.CreateUserAsync("str");
        var mediaId = await api.WithDbAsync(async db =>
        {
            var m = new Core.Models.Domain.MediaFiles
            {
                OwnerId = owner.Id, Kind = Core.Enums.MediaKind.Image, Purpose = Core.Enums.MediaPurpose.ChatImage, Status = Core.Enums.MediaStatus.Ready,
                StorageKey = $"Images/Chats/test/{Guid.NewGuid():N}.jpg", ContentType = "image/jpeg", SizeBytes = 10
            };
            db.MediaFiles.Add(m);
            await db.SaveChangesAsync();
            return m.Id;
        });
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/v1/media/{mediaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/v1/media/{mediaId}/stream")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync($"/api/v1/media/{mediaId}/stream?token=forged.token")).StatusCode);
    }

    [SqlServerFact]
    public async Task Stripe_webhooks_require_a_valid_signature_and_are_processed_once()
    {
        var client = api.CreateClient();
        var payload = JsonSerializer.Serialize(new { id = "evt_" + Guid.NewGuid().ToString("N"), type = "charge.succeeded", data = new { @object = new { id = "ch_1" } } });

        var unsigned = new StringContent(payload, Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/v1/webhooks/payments/stripe", unsigned)).StatusCode);

        async Task<HttpResponseMessage> SendSigned()
        {
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var sig = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(ApiFactory.StripeWebhookSecret), Encoding.UTF8.GetBytes($"{ts}.{payload}"))).ToLowerInvariant();
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/payments/stripe") { Content = content };
            request.Headers.Add("Stripe-Signature", $"t={ts},v1={sig}");
            return await client.SendAsync(request);
        }

        var first = await SendSigned();
        var second = await SendSigned();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Duplicate", (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString());
        Assert.Equal(1, await api.WithDbAsync(db => db.PaymentWebhookEvents.CountAsync(e => e.PayloadJson == payload)));
    }

    [SqlServerFact]
    public async Task Free_plan_daily_like_limit_is_enforced()
    {
        var me = await api.CreateUserAsync("lim", "Man");
        // Lower the free plan's limit to 2 for this test.
        await api.WithDbAsync(db => db.PlanFeatures.Where(f => f.Plan.Code == "free" && f.FeatureKey == Core.Constants.FeatureKeys.DailyLikes)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.Limit, 2)));
        try
        {
            var targets = new List<Guid>();
            for (var i = 0; i < 3; i++) targets.Add((await api.CreateUserAsync($"t{i}", "Woman")).Id);
            Assert.Equal(HttpStatusCode.OK, (await me.Client.PostAsync($"/api/v1/likes/{targets[0]}", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await me.Client.PostAsync($"/api/v1/likes/{targets[1]}", null)).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await me.Client.PostAsync($"/api/v1/likes/{targets[2]}", null)).StatusCode);
        }
        finally
        {
            await api.WithDbAsync(db => db.PlanFeatures.Where(f => f.Plan.Code == "free" && f.FeatureKey == Core.Constants.FeatureKeys.DailyLikes)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Limit, 50)));
        }
    }
}
