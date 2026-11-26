# Real-time API (SignalR)

Hub route: **`/hubs/chat`**. Protocol: JSON (default). Transports: WebSockets preferred, then Server-Sent Events, then long polling. The IIS WebSocket Protocol feature must be installed for WebSockets (see DEPLOYMENT-IIS.md).

## Authentication

Browsers can't set headers on WebSocket upgrades, so pass the **access token** (the same JWT the REST API uses) in the `access_token` query string. The server reads it only for paths under `/hubs`.

```js
const connection = new signalR.HubConnectionBuilder()
  .withUrl("https://api.example.com/hubs/chat", { accessTokenFactory: () => getFreshAccessToken() })
  .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
  .build();
```

- Access tokens are short-lived (15 min by default). `accessTokenFactory` is called on each (re)connect, so it should return a token you have refreshed through `POST /api/v1/auth/refresh-token`.
- The hub checks the session (`sid` claim) on connect and on every invocation. If the session was revoked (logout, password change, ban), the call fails with `SESSION_REVOKED` or `UNAUTHORIZED`. Refresh the token and reconnect, or sign the user out.
- Suspended or banned accounts can't connect.
- Proxies and server logs may record the query string. Keep request logging of `/hubs` query strings off at the proxy, and never log tokens on the client.

## Client → server methods

All IDs are GUIDs. Methods return a value or throw a `HubException`.

| Method | Arguments | Returns | Notes |
|---|---|---|---|
| `JoinConversation` | `conversationId` | – | Marks the conversation as "currently viewing" so pushes are suppressed for it. You must be a participant. |
| `LeaveConversation` | `conversationId` | – | Clears "viewing". |
| `SendMessage` | `conversationId`, `{ clientMessageId, type, content, replyToMessageId?, attachmentMediaIds? }` | `MessageResponseDto` | Idempotent per `(sender, clientMessageId)`: retrying with the same `clientMessageId` returns the original message. `type`: `Text`, `Image`, `Video`, `Voice`, `Gif`, `Sticker`. Attachments must be media you uploaded and that finished processing. |
| `EditMessage` | `messageId`, `content` | `MessageResponseDto` | Own text messages only, within the edit window (15 min by default). |
| `DeleteMessage` | `messageId`, `forEveryone` | – | `forEveryone=true` is allowed only for your own message within the window (60 min by default). Otherwise the message is hidden only for you. |
| `MarkAsDelivered` | `messageId` | – | Recipient only. |
| `MarkAsRead` | `messageId` | – | Recipient only. Also marks earlier messages as read. Read receipts are sent only if both users allow them. |
| `MarkConversationAsRead` | `conversationId` | – | |
| `StartTyping` / `StopTyping` | `conversationId` | – | Rate-limited. |
| `AddReaction` | `messageId`, `emoji` | – | One reaction per user per message; replaces any earlier one. |
| `RemoveReaction` | `messageId` | – | |
| `SendCallSignal` | `callId`, `type`, `payload` | – | WebRTC signaling relay. `type`: `offer`, `answer`, `ice-candidate`. `payload` is an opaque SDP or ICE JSON string, max 16 KB. Participants of an active call only. |

Rate limits (per user, per minute): messages 60, typing 120. Going over the limit returns `RATE_LIMITED`.

## Server → client events

Register handlers **before** `start()`. Events reach **all** of a user's connections (every device).

| Event | Payload (camelCase JSON) |
|---|---|
| `ReceiveMessage` | `MessageResponseDto`: new message for a recipient |
| `MessageSent` | `MessageResponseDto`: echo to the sender's other devices |
| `MessageDelivered` | `{ conversationId, messageId, userId, deliveredAt }` |
| `MessageRead` | `{ conversationId, messageId, userId, readAt }` (up to and including `messageId`) |
| `MessageEdited` | `MessageResponseDto` |
| `MessageDeleted` | `{ conversationId, messageId, forEveryone }` |
| `UserTyping` / `UserStoppedTyping` | `{ conversationId, userId }` |
| `UserOnline` / `UserOffline` | `{ userId, at }`: only for matches, and only when the user shows online status |
| `ReactionAdded` / `ReactionRemoved` | `{ conversationId, messageId, userId, emoji }` |
| `NewMatch` | `{ matchId, conversationId, user: { id, displayName, primaryPhotoUrl } }` |
| `ReceiveNotification` | `NotificationDto` (in-app notification) |
| `UnreadCountUpdated` | `{ unreadMessages, unreadNotifications }` |
| `ConversationUpdated` | `{ conversationId }`: refetch the conversation |
| `ConversationClosed` | `{ conversationId, reason }`: unmatch, block or moderation; disable the composer |
| `MediaProcessingCompleted` / `MediaProcessingFailed` | `{ mediaId, status, error? }` |
| `IncomingCall` | `{ callId, conversationId, type, caller: {...}, iceServers }` |
| `CallAccepted` / `CallDeclined` / `CallCancelled` / `CallEnded` | `{ callId, reason?, durationSeconds? }` |
| `CallSignal` | `{ callId, fromUserId, type, payload }` |

The field lists above show the main fields only. The C# records in `src/ratisparapi.Application/Features` are authoritative, and DTOs shared with REST also appear in Swagger (`/swagger` when `Swagger:Enabled=true`).

## Errors

A failing invocation rejects with a `HubException` whose message is a JSON string:

```json
{ "code": "NOT_A_PARTICIPANT", "message": "You are not part of this conversation.", "status": 403 }
```

Common codes: `UNAUTHORIZED`, `SESSION_REVOKED`, `VALIDATION_FAILED`, `NOT_FOUND`, `NOT_A_PARTICIPANT`, `BLOCKED`, `CONVERSATION_CLOSED`, `RATE_LIMITED`, `MESSAGE_EDIT_WINDOW_EXPIRED`, `CALL_UNAVAILABLE`, `BUSY`. Unexpected server errors return `INTERNAL_ERROR` without internal details.

## Reliability and sync

Real-time delivery is **best-effort**. The database is the source of truth.

1. On connect and on every `onreconnected`, sync over REST:
   - `GET /api/v1/conversations` (for unread counts and last messages)
   - `GET /api/v1/conversations/{id}/messages?after=<cursor>` for any open conversation
   - `GET /api/v1/notifications/unread-count`
2. Messages, receipts and matches are written to the DB first. Pushes go out after commit through the outbox, so a client that was offline will see everything on its next sync.
3. Always send with a client-generated `clientMessageId` (a UUID) and retry with the **same** ID after a timeout. The server deduplicates.
4. Order messages by `sentAt`, then `id`. Don't rely on the order events arrive in.

### Multiple servers

Behind a load balancer with more than one instance, set `Redis:Enabled=true` and `Redis:ConnectionString`. This enables the SignalR Redis backplane and shared presence. Use sticky sessions if long polling is allowed.

## Calls (WebRTC)

1. Caller: `POST /api/v1/calls/start` returns `{ callId, iceServers }`. The callee gets `IncomingCall` (plus an FCM push if offline).
2. Callee: `POST /api/v1/calls/{id}/accept` (or `/decline`). The caller gets `CallAccepted`.
3. Both sides exchange `offer`, `answer` and `ice-candidate` through `SendCallSignal`, and the other side receives `CallSignal`.
4. Either side calls `POST /api/v1/calls/{id}/end`. Unanswered calls time out after 45 s and are marked missed.

`iceServers` contains STUN and, when `WebRTC:TurnSharedSecret` is set, **time-limited TURN credentials** (coturn `use-auth-secret` REST scheme). Without TURN, calls fail for many users behind symmetric NAT. Media is peer-to-peer and DTLS-SRTP encrypted by WebRTC. The server never sees call media, but this is **not** a server-verified end-to-end encryption guarantee. Chat messages are encrypted in transit (TLS) and are **not** end-to-end encrypted.
