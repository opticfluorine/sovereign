# Account Management Tool

`Sovereign.ManageAccount` is a command-line tool for managing player accounts
directly on the server's SQLite database file. Use it for tasks that cannot be
performed from inside the game, such as resetting a forgotten password or
granting the Admin role when no admin exists yet.

The tool is included with the server in release packages and in the Windows
installer (as `Sovereign-ManageAccount` / `Sovereign.ManageAccount.exe`).

## Usage

```
Sovereign-ManageAccount <path-to-db> <command> <username> [args...]
```

Examples:

```
Sovereign-ManageAccount Data/sovereign.db setadmin alice true
Sovereign-ManageAccount Data/sovereign.db setpassword alice
Sovereign-ManageAccount Data/sovereign.db list
Sovereign-ManageAccount Data/sovereign.db list alice
```

## Commands

### setadmin

**Usage:** `setadmin <username> <true|false>`

Grants (`true`) or revokes (`false`) the Admin role for **every player
character** on the account. The Admin role is stored per player character, not
per account, so all characters of the account are updated; each affected
character is listed in the output.

### setpassword

**Usage:** `setpassword <username> [--password-stdin]`

Resets the account's password. The new password is hashed with the same
Argon2 parameters used by registration and login, so the new password works
immediately.

By default, the tool prompts for the new password with input hidden and asks
for confirmation. With `--password-stdin`, it reads a single line from
standard input instead, for scripted use. The password is never accepted as a
command-line argument, as command lines can be visible to other users of the
machine. New passwords must be at least 8 characters long.

### list

**Usage:** `list [username]`

Lists accounts with their player characters and admin state. Without a
username, all accounts are listed. Account IDs and password hashes are never
shown.

## Stopping the Server

**Stop the server before using `setadmin` or `setpassword`.** These commands
write to the database, and a write performed while the server is running can
be lost or corrupt data. The tool checks for a running server by attempting to
take an exclusive write lock on the database; if the lock cannot be acquired
within a few seconds, it exits with an error and makes no changes.

The `list` command is read-only and may be used while the server is running.

## Exit Codes

| Code | Meaning                                            |
|------|----------------------------------------------------|
| 0    | Success.                                           |
| 1    | Usage error (bad arguments, password mismatch).    |
| 2    | Account or player character not found.             |
| 3    | Database missing, not a Sovereign database, or locked by a running server. |

## See Also

* [Admin Chat Commands](admin_commands.md) — in-game commands available to
  players with the Admin role.
