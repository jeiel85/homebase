using System.Security.AccessControl;
using System.Security.Principal;
using LocalOpsBot.Core.Telegram;
using Xunit;

namespace LocalOpsBot.Tests.Core.Telegram;

/// <summary>#78, DECISIONS M-108: the bot token leaves the machine variable every user can read, and is never lost on the way.</summary>
public sealed class TelegramTokenStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hb-token-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _notes = new();
    private string TokenPath => Path.Combine(_dir, "secrets", "telegram-token");

    private sealed class FakeVariable(string? machine, string? process = null) : TelegramTokenStore.IVariable
    {
        public string? Machine { get; private set; } = machine;
        public string? Process { get; private set; } = process;
        public void Clear() => Machine = Process = null;
    }

    private string? Load(FakeVariable variable, bool mayMove = true, string? path = null) =>
        TelegramTokenStore.Load(path ?? TokenPath, variable, mayMove, (note, _) => _notes.Add(note), restrict: false);

    [Fact]
    public void The_service_moves_the_variable_into_the_file_and_uses_it_from_then_on()
    {
        var variable = new FakeVariable(" first ", "first");
        Assert.Equal("first", Load(variable));
        Assert.Null(variable.Machine);
        Assert.Null(variable.Process);
        Assert.True(TelegramTokenStore.Exists(TokenPath));
        Assert.DoesNotContain("first", Assert.Single(_notes)); // the log never holds the token

        Assert.Equal("first", Load(new FakeVariable(null)));
        // What Windows still hands the service from before the move doesn't win over the file.
        Assert.Equal("first", Load(new FakeVariable(null, "stale")));

        // Set again (an older setup script, or by hand): that one is newer.
        Assert.Equal("second", Load(new FakeVariable("second")));
        Assert.Equal("second", Load(new FakeVariable(null)));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(TokenPath)!)); // no staged copy left
    }

    [Fact]
    public void A_token_that_can_not_be_stored_stays_in_the_variable_and_still_works()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "a-file");
        File.WriteAllText(file, "");
        var variable = new FakeVariable("token");

        Assert.Equal("token", Load(variable, path: Path.Combine(file, "telegram-token")));
        Assert.Equal("token", variable.Machine);
        Assert.Contains("stays", Assert.Single(_notes));
    }

    [Fact]
    public void A_developer_run_reads_the_variable_and_moves_nothing()
    {
        var variable = new FakeVariable("token");
        Assert.Equal("token", Load(variable, mayMove: false));
        Assert.Equal("token", variable.Machine);
        Assert.False(TelegramTokenStore.Exists(TokenPath));
        Assert.Equal("mine", Load(new FakeVariable(null, "mine"), mayMove: false));
        Assert.Null(Load(new FakeVariable(null)));
    }

    [Fact]
    public void A_new_token_replaces_the_stored_one_and_removes_the_variable()
    {
        TelegramTokenStore.Set(TokenPath, "first", new FakeVariable(null), restrict: false);
        var variable = new FakeVariable("older");
        TelegramTokenStore.Set(TokenPath, "second", variable, restrict: false);
        Assert.Null(variable.Machine); // left there, it would replace the new one at the Agent's next start
        Assert.Equal("second", Load(new FakeVariable(null)));
    }

    [Theory]
    [InlineData("123456:ABCDEFGHIJKLMNOPQRSTUVWXYZ_-0123", true)]
    [InlineData("123456:ABCDEFGHIJKLMNOPQRSTUVWXYZ_-0123\n", false)]
    [InlineData("123456:short", false)]
    [InlineData("", false)]
    public void Knows_what_a_token_looks_like(string token, bool valid) =>
        Assert.Equal(valid, TelegramTokenStore.IsValid(token));

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("ENV:HOMEBASE_TELEGRAM_TOKEN", true)]
    [InlineData("ENV:MY_OWN_VARIABLE", false)]
    [InlineData("123456:abc", false)]
    public void The_store_is_used_unless_the_config_names_something_else(string? configured, bool used) =>
        Assert.Equal(used, TelegramTokenStore.IsUsedBy(configured));

    [Fact]
    public void Only_system_and_administrators_get_at_what_is_in_the_folder()
    {
        var rules = TelegramTokenStore.FolderSecurity().GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var inside = rules.Where(r => r.InheritanceFlags != InheritanceFlags.None).Select(r => ((SecurityIdentifier)r.IdentityReference)).ToList();
        Assert.Equal(2, inside.Count);
        Assert.Contains(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), inside);
        Assert.Contains(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), inside);
        Assert.True(TelegramTokenStore.FolderSecurity().AreAccessRulesProtected);
    }

    [Fact]
    public void A_user_who_may_only_list_the_folder_sees_that_there_is_a_token_but_can_not_read_it()
    {
        TelegramTokenStore.Save(TokenPath, "token", restrict: false);
        var file = new FileInfo(TokenPath);
        var closed = new FileSecurity();
        closed.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        closed.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(closed);
        try
        {
            Assert.True(TelegramTokenStore.Exists(TokenPath));
            Assert.Throws<UnauthorizedAccessException>(() => TelegramTokenStore.Read(TokenPath));
            Assert.Null(Load(new FakeVariable(null))); // noted, not thrown: the Agent starts without Telegram
            Assert.Single(_notes);
        }
        finally
        {
            var open = new FileSecurity();
            open.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
            file.SetAccessControl(open);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
