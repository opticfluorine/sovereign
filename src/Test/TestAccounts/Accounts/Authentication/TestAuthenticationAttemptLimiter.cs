// Sovereign Engine
// Copyright (c) 2026 opticfluorine
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sovereign.Accounts.Accounts.Authentication;
using Sovereign.EngineCore.Timing;
using Sovereign.EngineCore.Util;
using Sovereign.ServerCore.Configuration;
using Xunit;

namespace Sovereign.Accounts.Accounts.Authentication;

/// <summary>
///     Unit tests for AuthenticationAttemptLimiter.
/// </summary>
public class TestAuthenticationAttemptLimiter
{
    [Fact]
    public async Task ConcurrentAccess_DoesNotThrow()
    {
        var limiter = CreateLimiter(new AccountsOptions
        {
            MaxFailedLoginAttempts = 1000,
            LoginDenialPeriodSeconds = 1
        }, new FakeSystemTimer());

        using var start = new Barrier(8);
        var tasks = Enumerable.Range(0, 8).Select(taskIndex => Task.Run(() =>
        {
            start.SignalAndWait();
            for (var i = 0; i < 500; i++)
            {
                var username = $"user-{taskIndex}-{i}";
                limiter.RegisterFailedAttempt(username);
                limiter.IsAccountLoginDisabled(username);

                if (i % 10 == 0) limiter.PurgeExpiredRecords();
            }
        })).ToArray();

        await Task.WhenAll(tasks);
    }

    [Fact]
    public void RegisterFailedAttempt_AtCapacity_EvictsOldestRecords()
    {
        var limiter = CreateLimiter(new AccountsOptions
        {
            MaxFailedLoginTrackingRecords = 10
        }, new FakeSystemTimer());

        for (var i = 0; i < 20; i++) limiter.RegisterFailedAttempt($"user-{i}");

        Assert.Equal(10, limiter.TrackedRecordCount);
        for (var i = 0; i < 10; i++) Assert.False(limiter.IsTracking($"user-{i}"));
        for (var i = 10; i < 20; i++) Assert.True(limiter.IsTracking($"user-{i}"));
    }

    [Fact]
    public void PurgeExpiredRecords_RemovesOnlyExpiredRecords()
    {
        var timer = new FakeSystemTimer();
        var limiter = CreateLimiter(new AccountsOptions
        {
            LoginDenialPeriodSeconds = 100
        }, timer);

        limiter.RegisterFailedAttempt("expired");
        timer.Time = 101 * Units.SystemTime.Second;
        limiter.RegisterFailedAttempt("fresh");

        limiter.PurgeExpiredRecords();

        Assert.False(limiter.IsTracking("expired"));
        Assert.True(limiter.IsTracking("fresh"));
    }

    [Fact]
    public void Lockout_RemainsUntilDenialPeriodElapses()
    {
        var timer = new FakeSystemTimer();
        var limiter = CreateLimiter(new AccountsOptions
        {
            MaxFailedLoginAttempts = 3,
            LoginDenialPeriodSeconds = 100
        }, timer);

        for (var i = 0; i < 3; i++) limiter.RegisterFailedAttempt("alice");
        Assert.True(limiter.IsAccountLoginDisabled("alice"));

        timer.Time = 50 * Units.SystemTime.Second;
        limiter.PurgeExpiredRecords();
        Assert.True(limiter.IsAccountLoginDisabled("alice"));

        timer.Time = 102 * Units.SystemTime.Second;
        limiter.PurgeExpiredRecords();
        Assert.False(limiter.IsAccountLoginDisabled("alice"));
    }

    /// <summary>
    ///     Creates a limiter for testing.
    /// </summary>
    /// <param name="options">Accounts options.</param>
    /// <param name="timer">System timer.</param>
    /// <returns>Limiter under test.</returns>
    private static AuthenticationAttemptLimiter CreateLimiter(AccountsOptions options,
        ISystemTimer timer)
    {
        return new AuthenticationAttemptLimiter(Options.Create(options), timer,
            NullLogger<AuthenticationAttemptLimiter>.Instance);
    }

    /// <summary>
    ///     System timer fake whose time can be set directly by tests.
    /// </summary>
    private sealed class FakeSystemTimer : ISystemTimer
    {
        /// <summary>
        ///     Current system time in microseconds.
        /// </summary>
        public ulong Time { get; set; }

        /// <summary>
        ///     Gets the current system time in microseconds.
        /// </summary>
        /// <returns>Current system time in microseconds.</returns>
        public ulong GetTime()
        {
            return Time;
        }
    }
}
