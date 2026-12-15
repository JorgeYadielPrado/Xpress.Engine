namespace Xpress.Engine.Host.Models;

/// <summary>Un evento ya redactado para la interfaz.</summary>
internal sealed record FeedItem(
    long Seq, DateTime At,
    [property: System.ComponentModel.DataAnnotations.AllowedValues("ok", "bad", "warn", "mute", "acc")] string Level,
    string Text);
