using System;

namespace fluxel.Models.Users.Flags;

[Flags]
public enum UserIncludes
{
    CreatedAt = 1 << 0,
    LastLogin = 1 << 1,
    Following = 1 << 2,
    Flags = 1 << 3
}
