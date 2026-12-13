/*
 * Sovereign Engine
 * Copyright (c) 2019 opticfluorine
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sovereign.EngineCore.Timing;
using Sovereign.EngineCore.Util;
using Sovereign.ServerCore.Configuration;

namespace Sovereign.Accounts.Accounts.Authentication;

/// <summary>
///     Responsible for limiting the number of failed login attempts in a given
///     time period, restricting account login if the maximum rate is exceeded.
/// </summary>
public sealed class AuthenticationAttemptLimiter
{
    /// <summary>
    ///     Attempt records per username.
    /// </summary>
    private readonly IDictionary<string, AttemptRecord> attemptRecords
        = new Dictionary<string, AttemptRecord>();

    private readonly AccountsOptions config;

    private readonly ILogger<AuthenticationAttemptLimiter> logger;

    private readonly Lock stateLock = new();

    private readonly ISystemTimer systemTimer;

    private long nextInsertionSequence;

    /// <summary>
    ///     Creates a new attempt limiter.
    /// </summary>
    /// <param name="config">Accounts configuration.</param>
    /// <param name="systemTimer">System timer.</param>
    /// <param name="logger">Logger.</param>
    public AuthenticationAttemptLimiter(IOptions<AccountsOptions> config,
        ISystemTimer systemTimer,
        ILogger<AuthenticationAttemptLimiter> logger)
    {
        this.config = config.Value;
        this.systemTimer = systemTimer;
        this.logger = logger;
    }

    /// <summary>
    ///     Number of usernames currently being tracked. Intended for testing.
    /// </summary>
    internal int TrackedRecordCount
    {
        get
        {
            lock (stateLock)
            {
                return attemptRecords.Count;
            }
        }
    }

    /// <summary>
    ///     Determines whether the account with the given username is currently
    ///     denied login due to exceeding the maximum allowed login attempt rate.
    /// </summary>
    /// <param name="username"></param>
    /// <returns></returns>
    public bool IsAccountLoginDisabled(string username)
    {
        lock (stateLock)
        {
            return attemptRecords.TryGetValue(username, out var record) &&
                   record.FailedAttemptCount >= config.MaxFailedLoginAttempts;
        }
    }

    /// <summary>
    ///     Registers a failed login attempt for the given username.
    /// </summary>
    /// <param name="username">Username.</param>
    public void RegisterFailedAttempt(string username)
    {
        lock (stateLock)
        {
            if (!attemptRecords.TryGetValue(username, out var record))
            {
                if (config.MaxFailedLoginTrackingRecords > 0 &&
                    attemptRecords.Count >= config.MaxFailedLoginTrackingRecords)
                    EvictOldestRecord();

                record = new AttemptRecord
                {
                    InsertionSequence = nextInsertionSequence++
                };
                attemptRecords[username] = record;
            }

            record.FailedAttemptCount++;
            record.LastAttemptSystemTime = systemTimer.GetTime();
        }
    }

    /// <summary>
    ///     Purges any attempt records that have expired.
    /// </summary>
    public void PurgeExpiredRecords()
    {
        lock (stateLock)
        {
            var currentSystemTime = systemTimer.GetTime();

            // Snapshot the keys so that removing records does not invalidate the enumeration.
            foreach (var username in attemptRecords.Keys.ToList())
            {
                var record = attemptRecords[username];
                var deltaSec = (currentSystemTime - record.LastAttemptSystemTime)
                               / Units.SystemTime.Second;
                if (deltaSec > (ulong)config.LoginDenialPeriodSeconds)
                    // Login denial period is elapsed, purge record.
                    attemptRecords.Remove(username);
            }
        }
    }

    /// <summary>
    ///     Determines whether the given username is currently tracked. Intended for testing.
    /// </summary>
    /// <param name="username">Username.</param>
    /// <returns>Whether the username is tracked.</returns>
    internal bool IsTracking(string username)
    {
        lock (stateLock)
        {
            return attemptRecords.ContainsKey(username);
        }
    }

    /// <summary>
    ///     Evicts the record with the oldest last attempt time.
    /// </summary>
    private void EvictOldestRecord()
    {
        string? oldestUsername = null;
        var oldestTime = ulong.MaxValue;
        var oldestSequence = long.MaxValue;

        foreach (var (username, record) in attemptRecords)
        {
            // Prefer the oldest last attempt time, breaking ties by insertion order.
            if (oldestUsername == null ||
                record.LastAttemptSystemTime < oldestTime ||
                (record.LastAttemptSystemTime == oldestTime &&
                 record.InsertionSequence < oldestSequence))
            {
                oldestUsername = username;
                oldestTime = record.LastAttemptSystemTime;
                oldestSequence = record.InsertionSequence;
            }
        }

        if (oldestUsername == null) return;

        attemptRecords.Remove(oldestUsername);
        logger.LogDebug("Evicted oldest failed login attempt record; {Count} records remain.",
            attemptRecords.Count);
    }

    /// <summary>
    ///     Tracking class for login attempts.
    /// </summary>
    private sealed class AttemptRecord
    {
        /// <summary>
        ///     Failed attempt count.
        /// </summary>
        public int FailedAttemptCount { get; set; }

        /// <summary>
        ///     System time of the last failed login attempt.
        /// </summary>
        public ulong LastAttemptSystemTime { get; set; }

        /// <summary>
        ///     Order in which the record was inserted, used to break ties on the last attempt time.
        /// </summary>
        public long InsertionSequence { get; set; }
    }
}
