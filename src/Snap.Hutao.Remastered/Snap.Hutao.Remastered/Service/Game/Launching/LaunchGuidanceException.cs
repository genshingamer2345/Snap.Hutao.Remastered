// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.Service.Game.Launching;

public sealed class LaunchGuidanceException : Exception
{
    public LaunchGuidanceException(string title, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Title = title;
    }

    public string Title { get; }
}
