using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ratisparapi.Application.Common;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Events;
using ratisparapi.Application.Features.Admin;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Application.Features.Billing;
using ratisparapi.Application.Features.Privacy;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Application.Features.Matching;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Features.Safety;
using ratisparapi.Application.Features.Discovery;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;

namespace ratisparapi.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AuthOptions>().Bind(configuration.GetSection(AuthOptions.Section)).ValidateDataAnnotations()
            .Validate(o => o.MinimumAge >= 18, "Authentication:MinimumAge cannot be below 18.").ValidateOnStart();

        services.AddOptions<DatingOptions>().Bind(configuration.GetSection(DatingOptions.Section)).ValidateDataAnnotations()
            .Validate(o => o.DefaultMaxDistanceKm <= o.MaxDistanceKm, "DatingPreferences:DefaultMaxDistanceKm cannot exceed MaxDistanceKm.").ValidateOnStart();
        services.AddOptions<MatchingAlgorithmOptions>().Bind(configuration.GetSection(MatchingAlgorithmOptions.Section)).ValidateDataAnnotations()
            .Validate(o => o.TotalWeight > 0, "MatchingAlgorithm weights must not all be zero.").ValidateOnStart();
        services.AddOptions<ChatOptions>().Bind(configuration.GetSection(ChatOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<LikesOptions>().Bind(configuration.GetSection(LikesOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<FileStorageOptions>().Bind(configuration.GetSection(FileStorageOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<MediaUploadOptions>().Bind(configuration.GetSection(MediaUploadOptions.Section)).ValidateDataAnnotations()
            .Validate(o => Enum.GetValues<Core.Enums.MediaPurpose>().All(o.Limits.ContainsKey), "MediaUploadLimits:Limits must define every media purpose.")
            .ValidateOnStart();
        services.AddOptions<FfmpegOptions>().Bind(configuration.GetSection(FfmpegOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<ModerationOptions>().Bind(configuration.GetSection(ModerationOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<FirebaseOptions>().Bind(configuration.GetSection(FirebaseOptions.Section));
        services.AddOptions<SmsOptions>().Bind(configuration.GetSection(SmsOptions.Section));
        services.AddOptions<WebRtcOptions>().Bind(configuration.GetSection(WebRtcOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<VerificationOptions>().Bind(configuration.GetSection(VerificationOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PaymentProvidersOptions>().Bind(configuration.GetSection(PaymentProvidersOptions.Section));
        services.AddOptions<DataRetentionOptions>().Bind(configuration.GetSection(DataRetentionOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PrivacyOptions>().Bind(configuration.GetSection(PrivacyOptions.Section)).ValidateDataAnnotations().ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountGuard, AccountGuard>();
        services.AddScoped<IEntitlementService, EntitlementService>();
        services.AddScoped<IProfileReader, ProfileReader>();
        services.AddScoped<IProfileCompletionService, ProfileCompletionService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IPreferencesService, PreferencesService>();
        services.AddScoped<IDiscoveryService, DiscoveryService>();

        services.AddScoped<IOutbox, Outbox>();
        services.AddScoped<IUserSummaryReader, UserSummaryReader>();
        services.AddScoped<IConversationAccess, ConversationAccess>();
        services.AddScoped<ILikeService, LikeService>();
        services.AddScoped<IMatchService, MatchService>();
        services.AddScoped<IBlockService, BlockService>();
        services.AddScoped<IConversationService, ConversationService>();
        services.AddScoped<IMessageService, MessageService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IMediaUploadService, MediaUploadService>();
        services.AddScoped<IMediaService, MediaService>();
        services.AddScoped<IProfileMediaService, ProfileMediaService>();
        services.AddScoped<IMediaModerationService, MediaModerationService>();
        services.AddScoped<INotificationInboxService, NotificationInboxService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IModerationService, ModerationService>();
        services.AddScoped<IVerificationService, VerificationService>();
        services.AddScoped<ICallService, CallService>();
        services.AddScoped<ISubscriptionService, SubscriptionService>();
        services.AddScoped<IPaymentWebhookService, PaymentWebhookService>();
        services.AddScoped<IDataExportService, DataExportService>();
        services.AddScoped<IAccountDeletionService, AccountDeletionService>();
        services.AddScoped<ITermsService, TermsService>();
        services.AddScoped<IAdminModerationService, AdminModerationService>();
        services.AddScoped<IAdminSystemService, AdminSystemService>();

        services.AddScoped<IOutboxEventHandler<MatchCreatedEvent>, MatchCreatedHandler>();
        services.AddScoped<IOutboxEventHandler<LikeReceivedEvent>, LikeReceivedHandler>();
        services.AddScoped<IOutboxEventHandler<MessageCreatedEvent>, MessageCreatedHandler>();
        return services;
    }
}
