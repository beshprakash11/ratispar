using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class ConversationsConfiguration : IEntityTypeConfiguration<Conversations>
{
    public void Configure(EntityTypeBuilder<Conversations> b)
    {
        b.Property(x => x.ClosedReason).HasMaxLength(50);
        b.HasIndex(x => x.MatchId).IsUnique();
        b.HasIndex(x => x.LastMessageAt);
        b.HasOne(x => x.Match).WithOne(x => x.Conversation).HasForeignKey<Conversations>(x => x.MatchId).OnDelete(DeleteBehavior.NoAction);
        b.HasMany(x => x.Participants).WithOne(x => x.Conversation).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Messages).WithOne(x => x.Conversation).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ConversationParticipantsConfiguration : IEntityTypeConfiguration<ConversationParticipants>
{
    public void Configure(EntityTypeBuilder<ConversationParticipants> b)
    {
        b.HasIndex(x => new { x.ConversationId, x.UserId }).IsUnique();
        b.HasIndex(x => new { x.UserId, x.IsArchived });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class MessagesConfiguration : IEntityTypeConfiguration<Messages>
{
    public void Configure(EntityTypeBuilder<Messages> b)
    {
        b.Property(x => x.Content).HasMaxLength(4000);
        b.HasIndex(x => new { x.SenderId, x.ClientMessageId }).IsUnique();
        b.HasIndex(x => new { x.ConversationId, x.SentAt, x.Id }).IsDescending(false, true, true).HasDatabaseName("IX_Messages_History");
        b.HasIndex(x => new { x.ConversationId, x.UpdatedAt }).HasDatabaseName("IX_Messages_Sync");
        b.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.ReplyToMessage).WithMany().HasForeignKey(x => x.ReplyToMessageId).OnDelete(DeleteBehavior.NoAction);
        b.HasMany(x => x.Attachments).WithOne(x => x.Message).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Receipts).WithOne(x => x.Message).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Reactions).WithOne(x => x.Message).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class MessageAttachmentsConfiguration : IEntityTypeConfiguration<MessageAttachments>
{
    public void Configure(EntityTypeBuilder<MessageAttachments> b)
    {
        b.HasIndex(x => new { x.MessageId, x.MediaFileId }).IsUnique();
        b.HasIndex(x => x.MediaFileId);
        b.HasOne(x => x.MediaFile).WithMany().HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class MessageReceiptsConfiguration : IEntityTypeConfiguration<MessageReceipts>
{
    public void Configure(EntityTypeBuilder<MessageReceipts> b)
    {
        b.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique();
        b.HasIndex(x => new { x.UserId, x.ReadAt });
    }
}

public sealed class MessageReactionsConfiguration : IEntityTypeConfiguration<MessageReactions>
{
    public void Configure(EntityTypeBuilder<MessageReactions> b)
    {
        b.Property(x => x.Emoji).HasMaxLength(32).IsRequired();
        b.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique();
    }
}

public sealed class MessageUserStatesConfiguration : IEntityTypeConfiguration<MessageUserStates>
{
    public void Configure(EntityTypeBuilder<MessageUserStates> b)
    {
        b.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class CallSessionsConfiguration : IEntityTypeConfiguration<CallSessions>
{
    public void Configure(EntityTypeBuilder<CallSessions> b)
    {
        b.Property(x => x.EndReason).HasMaxLength(50);
        b.HasIndex(x => new { x.CallerId, x.CreatedAt });
        b.HasIndex(x => new { x.CalleeId, x.CreatedAt });
        b.HasIndex(x => new { x.Status, x.ExpiresAt });
        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.CallerId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.CalleeId).OnDelete(DeleteBehavior.NoAction);
    }
}
