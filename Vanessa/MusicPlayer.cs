using System;
using Kxnrl.Vanessa.Models;

namespace Kxnrl.Vanessa;

internal enum PlayerKind { NetEase, Tencent }

internal interface IMusicPlayer : IDisposable
{
    string Name { get; }
    PlayerKind Kind { get; }

    bool Validate(int pid);

    PlayerInfo? GetPlayerInfo();
}
