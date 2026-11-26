namespace ratisparapi.Application.Events;

public sealed record MatchCreatedEvent(Guid MatchId, Guid ConversationId, Guid User1Id, Guid User2Id);
public sealed record LikeReceivedEvent(Guid SenderId, Guid ReceiverId, bool IsSuperLike);
public sealed record MessageCreatedEvent(Guid MessageId, Guid ConversationId, Guid SenderId, Guid RecipientId);
