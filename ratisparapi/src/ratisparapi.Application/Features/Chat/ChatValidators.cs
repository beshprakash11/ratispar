using FluentValidation;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;

namespace ratisparapi.Application.Features.Chat;

public sealed class SendMessageValidator : AbstractValidator<SendMessageDto>
{
    public SendMessageValidator(IOptions<ChatOptions> options)
    {
        var o = options.Value;
        RuleFor(x => x.ClientMessageId).NotEmpty();
        RuleFor(x => x.Type).IsInEnum().NotEqual(Core.Enums.MessageType.System).WithMessage("System messages cannot be sent by clients.");
        RuleFor(x => x.Content).MaximumLength(o.MaxMessageLength);
        RuleFor(x => x.AttachmentMediaIds).Must(a => a is null || (a.Count <= o.MaxAttachments && a.Distinct().Count() == a.Count))
            .WithMessage($"At most {o.MaxAttachments} distinct attachments are allowed.");
    }
}

public sealed class EditMessageValidator : AbstractValidator<EditMessageDto>
{
    public EditMessageValidator(IOptions<ChatOptions> options) =>
        RuleFor(x => x.Content).NotEmpty().MaximumLength(options.Value.MaxMessageLength);
}

public sealed class ReactionRequestValidator : AbstractValidator<ReactionRequestDto>
{
    public ReactionRequestValidator() =>
        RuleFor(x => x.Emoji).NotEmpty().MaximumLength(32)
            .Must(e => !e.Any(char.IsLetterOrDigit)).WithMessage("A reaction must be an emoji.");
}

public sealed class MessageSearchQueryValidator : AbstractValidator<MessageSearchQuery>
{
    public MessageSearchQueryValidator()
    {
        RuleFor(x => x.Q).NotEmpty().Length(2, 100);
        RuleFor(x => x.Limit).InclusiveBetween(1, 100).When(x => x.Limit.HasValue);
    }
}

public sealed class MessageHistoryQueryValidator : AbstractValidator<MessageHistoryQuery>
{
    public MessageHistoryQueryValidator() => RuleFor(x => x.Limit).InclusiveBetween(1, 100).When(x => x.Limit.HasValue);
}
