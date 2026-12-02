namespace ratisparapi.Core.Enums;

public enum ConversationStatus { Active = 0, Closed = 1 }

/// <summary>Replies are any message type with ReplyToMessageId set.</summary>
public enum MessageType { Text = 0, Image = 1, MultipleImages = 2, Video = 3, Audio = 4, VoiceNote = 5, Gif = 6, Emoji = 7, System = 8 }

public enum CallType { Audio = 0, Video = 1 }

public enum CallStatus { Ringing = 0, Accepted = 1, Declined = 2, Cancelled = 3, Missed = 4, Ended = 5, Busy = 6, Expired = 7 }
