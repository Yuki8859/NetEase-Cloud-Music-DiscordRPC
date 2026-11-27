using System;
using Kxnrl.Vanessa.Models;

namespace Kxnrl.Vanessa;

internal interface IMusicPlayer : IDisposable
{
    string Name { get; }

    bool Validate(int pid);

    PlayerInfo? GetPlayerInfo();
}
