using System;
using System.IO;
using DollMI.Core.Apply;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The sharing-violation → "game is running" recogniser: a locked-file failure gives one steer instead of
/// bare OS text, and a sharing violation is only ever read as "busy".
/// </summary>
public class GameBusyTests
{
    private static IOException Sharing() => new("locked") { HResult = unchecked((int)0x80070020) };   // ERROR_SHARING_VIOLATION (32)
    private static IOException Lock() => new("locked") { HResult = unchecked((int)0x80070021) };       // ERROR_LOCK_VIOLATION (33)

    [Fact]
    public void IsSharingViolation_TrueForASharingOrLockViolation()
    {
        Assert.True(GameBusy.IsSharingViolation(Sharing()));
        Assert.True(GameBusy.IsSharingViolation(Lock()));
    }

    [Fact]
    public void IsSharingViolation_WalksInnerExceptions()
    {
        // A caller wraps the file failure in its own exception; the sharing violation is the inner one.
        var wrapped = new InvalidOperationException("couldn't rename the mod folder", Sharing());
        Assert.True(GameBusy.IsSharingViolation(wrapped));
    }

    [Fact]
    public void IsSharingViolation_FalseForUnrelatedFailures()
    {
        Assert.False(GameBusy.IsSharingViolation(new IOException("disk full") { HResult = unchecked((int)0x80070070) }));
        Assert.False(GameBusy.IsSharingViolation(new InvalidOperationException("conflict")));
        Assert.False(GameBusy.IsSharingViolation(null));
    }

    [Fact]
    public void SteerFor_AppendsTheSteerOnlyForASharingViolation()
    {
        Assert.Equal(" " + GameBusy.Steer, GameBusy.SteerFor(Sharing()));
        Assert.Equal("", GameBusy.SteerFor(new InvalidOperationException("nope")));
        Assert.Contains("close it and try again", GameBusy.Steer);
    }
}
