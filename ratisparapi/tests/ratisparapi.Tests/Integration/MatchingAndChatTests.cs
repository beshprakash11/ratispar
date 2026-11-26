using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ratisparapi.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class MatchingAndChatTests(ApiFactory api)
{
    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json)).GetProperty("data");
    }

    [SqlServerFact]
    public async Task Simultaneous_reciprocal_likes_create_exactly_one_match_and_conversation()
    {
        var a = await api.CreateUserAsync("ann", "Woman");
        var b = await api.CreateUserAsync("bob", "Man");

        var results = await Task.WhenAll(
            a.Client.PostAsync($"/api/v1/likes/{b.Id}", null),
            b.Client.PostAsync($"/api/v1/likes/{a.Id}", null));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var (u1, u2) = a.Id.CompareTo(b.Id) < 0 ? (a.Id, b.Id) : (b.Id, a.Id);
        var matches = await api.WithDbAsync(db => db.Matches.CountAsync(m => m.User1Id == u1 && m.User2Id == u2));
        var conversations = await api.WithDbAsync(db => db.Conversations.CountAsync(c => c.Match.User1Id == u1 && c.Match.User2Id == u2));
        Assert.Equal(1, matches);
        Assert.Equal(1, conversations);
    }

    [SqlServerFact]
    public async Task Self_like_is_rejected()
    {
        var a = await api.CreateUserAsync("self");
        var r = await a.Client.PostAsync($"/api/v1/likes/{a.Id}", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [SqlServerFact]
    public async Task Messages_are_idempotent_receipts_update_and_outsiders_cannot_read()
    {
        var a = await api.CreateUserAsync("cara", "Woman");
        var b = await api.CreateUserAsync("dan", "Man");
        var outsider = await api.CreateUserAsync("eve", "Woman");
        await a.Client.PostAsync($"/api/v1/likes/{b.Id}", null);
        var match = await DataAsync(await b.Client.PostAsync($"/api/v1/likes/{a.Id}", null));
        var conversationId = match.GetProperty("conversationId").GetGuid();

        var clientMessageId = Guid.NewGuid();
        var body = new { clientMessageId, type = "Text", content = "Hello!" };
        var first = await DataAsync(await a.Client.PostAsJsonAsync($"/api/v1/conversations/{conversationId}/messages", body, ApiFactory.Json));
        var retry = await DataAsync(await a.Client.PostAsJsonAsync($"/api/v1/conversations/{conversationId}/messages", body, ApiFactory.Json));
        Assert.Equal(first.GetProperty("id").GetGuid(), retry.GetProperty("id").GetGuid());
        Assert.Equal(1, await api.WithDbAsync(db => db.Messages.CountAsync(m => m.ConversationId == conversationId)));

        var unread = await DataAsync(await b.Client.GetAsync("/api/v1/conversations/unread-count"));
        Assert.Equal(1, unread.GetProperty("messages").GetInt32());
        (await b.Client.PostAsync($"/api/v1/conversations/{conversationId}/read", null)).EnsureSuccessStatusCode();
        unread = await DataAsync(await b.Client.GetAsync("/api/v1/conversations/unread-count"));
        Assert.Equal(0, unread.GetProperty("messages").GetInt32());

        var history = await DataAsync(await a.Client.GetAsync($"/api/v1/conversations/{conversationId}/messages"));
        Assert.Equal("Read", history.GetProperty("items")[0].GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Client.GetAsync($"/api/v1/conversations/{conversationId}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Client.PostAsJsonAsync($"/api/v1/conversations/{conversationId}/messages",
            new { clientMessageId = Guid.NewGuid(), type = "Text", content = "hi" }, ApiFactory.Json)).StatusCode);

        // Only the sender may edit.
        var messageId = first.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Client.PatchAsJsonAsync($"/api/v1/messages/{messageId}", new { content = "hacked" }, ApiFactory.Json)).StatusCode);
    }

    [SqlServerFact]
    public async Task Blocking_closes_the_conversation_and_hides_users_from_each_other()
    {
        var a = await api.CreateUserAsync("fay", "Woman", 48.137, 11.575);
        var b = await api.CreateUserAsync("gus", "Man", 48.138, 11.576);
        await a.Client.PostAsync($"/api/v1/likes/{b.Id}", null);
        var match = await DataAsync(await b.Client.PostAsync($"/api/v1/likes/{a.Id}", null));
        var conversationId = match.GetProperty("conversationId").GetGuid();

        (await a.Client.PostAsync($"/api/v1/blocks/{b.Id}", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await b.Client.PostAsJsonAsync($"/api/v1/conversations/{conversationId}/messages",
            new { clientMessageId = Guid.NewGuid(), type = "Text", content = "still there?" }, ApiFactory.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Client.GetAsync($"/api/v1/users/{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Client.PostAsync($"/api/v1/likes/{a.Id}", null)).StatusCode);

        // Unblocking does not restore the conversation.
        (await a.Client.DeleteAsync($"/api/v1/blocks/{b.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await a.Client.GetAsync($"/api/v1/conversations/{conversationId}")).StatusCode);
    }

    [SqlServerFact]
    public async Task Discovery_excludes_blocked_and_banned_users_and_never_returns_coordinates()
    {
        var me = await api.CreateUserAsync("hal", "Man", 50.11, 8.68);
        var visible = await api.CreateUserAsync("ivy", "Woman", 50.111, 8.681);
        var blocked = await api.CreateUserAsync("jo", "Woman", 50.112, 8.682);
        var banned = await api.CreateUserAsync("kim", "Woman", 50.113, 8.683);
        (await me.Client.PostAsync($"/api/v1/blocks/{blocked.Id}", null)).EnsureSuccessStatusCode();
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == banned.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccountStatus, Core.Enums.AccountStatus.Banned)));

        var response = await me.Client.GetAsync("/api/v1/discovery/nearby?maxDistanceKm=50&limit=50");
        var raw = await response.Content.ReadAsStringAsync();
        var data = await DataAsync(response);
        var ids = data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("profile").GetProperty("id").GetGuid()).ToList();

        Assert.Contains(visible.Id, ids);
        Assert.DoesNotContain(blocked.Id, ids);
        Assert.DoesNotContain(banned.Id, ids);
        Assert.DoesNotContain(me.Id, ids);
        Assert.DoesNotContain("latitude", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("8.681", raw);
    }
}
