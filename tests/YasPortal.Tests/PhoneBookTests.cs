using YasPortal.Domain.PhoneBook;
using Xunit;

namespace YasPortal.Tests;

// Phone book tests: contact and group validation, number and email checks, digit and letter normalisation for searching, and hiding inactive entries.
public sealed class PhoneBookTests
{
    private static Contact C(Guid group, string name, string? ext = "100", string? phone = null, string? mobile = null,
        string? title = null, string? email = null, string? note = null, int order = 1) =>
        new(group, name, title, ext, phone, mobile, email, note, order);

    [Fact]
    public void Contact_needs_a_name_a_group_and_one_number()
    {
        var g = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => C(g, "  "));
        Assert.Throws<ArgumentException>(() => C(Guid.Empty, "علی"));
        var ex = Assert.Throws<ArgumentException>(() => C(g, "علی", ext: null));
        Assert.Equal("number", ex.ParamName);
        Assert.Equal("100", C(g, "علی").Extension);
    }

    [Fact]
    public void Numbers_are_stored_with_latin_digits_and_reject_letters()
    {
        var g = Guid.NewGuid();
        var c = C(g, "علی", ext: "۱۲۳", phone: "۰۲۱-۸۸۸۸۸۸۸۸", mobile: "٠٩١٢٣٤٥٦٧٨٩");
        Assert.Equal("123", c.Extension);
        Assert.Equal("021-88888888", c.Phone);
        Assert.Equal("09123456789", c.Mobile);
        Assert.Throws<ArgumentException>(() => C(g, "علی", phone: "abc"));
        Assert.Throws<ArgumentException>(() => C(g, "علی", phone: "12ab"));
    }

    [Theory]
    [InlineData("a@b.ir", true)]
    [InlineData("user@mail.example.com", true)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.ir", false)]
    [InlineData("@c.ir", false)]
    [InlineData("a@@c.ir", false)]
    public void Email_is_checked_loosely(string email, bool valid)
    {
        var g = Guid.NewGuid();
        if (valid) Assert.Equal(email, C(g, "علی", email: email).Email);
        else Assert.Equal("email", Assert.Throws<ArgumentException>(() => C(g, "علی", email: email)).ParamName);
    }

    [Fact]
    public void Group_name_is_required()
    {
        Assert.Throws<ArgumentException>(() => new ContactGroup(" ", 1));
        Assert.Equal("مالی", new ContactGroup(" مالی ", 1).Name);
    }

    [Fact]
    public void Normalize_unifies_digits_and_arabic_letters()
    {
        Assert.Equal("0912 علی", PhoneBookText.Normalize("۰۹۱۲ علي"));
        Assert.Equal("کتاب", PhoneBookText.Normalize("كتاب"));
        Assert.Equal("می خواهم", PhoneBookText.Normalize("می‌خواهم"));
        Assert.Equal("", PhoneBookText.Normalize(null));
    }

    [Fact]
    public void Search_finds_every_word_in_any_field_with_either_digit_style()
    {
        var g = new ContactGroup("مالی", 1);
        var c = C(g.Id, "علی رضایی", ext: "214", mobile: "09121234567", title: "مدیر مالی");
        Assert.True(PhoneBookText.ContainsAllWords(PhoneBookTree.SearchText(c), "رضایی مدیر"));
        Assert.True(PhoneBookText.ContainsAllWords(PhoneBookTree.SearchText(c), "۲۱۴"));
        Assert.True(PhoneBookText.ContainsAllWords(PhoneBookTree.SearchText(c), "0912"));
        Assert.False(PhoneBookText.ContainsAllWords(PhoneBookTree.SearchText(c), "رضایی حسابدار"));
        Assert.True(PhoneBookText.ContainsAllWords("x", "   "));
    }

    [Fact]
    public void Build_hides_inactive_groups_and_contacts_unless_asked_and_orders_them()
    {
        var a = new ContactGroup("ب", 2); var b = new ContactGroup("الف", 1); var off = new ContactGroup("خاموش", 3); off.Deactivate();
        var c1 = C(a.Id, "زهرا", order: 2); var c2 = C(a.Id, "امیر", order: 1); var c3 = C(a.Id, "نادر"); c3.Deactivate(); var c4 = C(off.Id, "ناشناس");
        var orphan = C(Guid.NewGuid(), "بی‌گروه");

        var tree = PhoneBookTree.Build([a, b, off], [c1, c2, c3, c4, orphan]);
        Assert.Equal(new[] { "الف", "ب" }, tree.Groups.Select(x => x.Group.Name));
        Assert.Equal(new[] { "امیر", "زهرا" }, tree.Groups[1].Contacts.Select(x => x.FullName));
        Assert.Equal(2, tree.TotalContacts);

        var all = PhoneBookTree.Build([a, b, off], [c1, c2, c3, c4, orphan], includeInactive: true);
        Assert.Equal(3, all.Groups.Count);
        Assert.Equal(4, all.TotalContacts);
    }

    [Fact]
    public void General_search_keeps_matching_contacts_and_whole_groups_whose_name_matches()
    {
        var fin = new ContactGroup("امور مالی", 1); var it = new ContactGroup("فناوری", 2);
        var tree = PhoneBookTree.Build([fin, it], [C(fin.Id, "علی رضایی", ext: "214"), C(fin.Id, "سارا احمدی", ext: "215"), C(it.Id, "رضا کریمی", ext: "300")]);

        var byName = tree.Filter("رضایی");
        Assert.Single(byName.Groups);
        Assert.Equal(["علی رضایی"], byName.Groups[0].Contacts.Select(x => x.FullName));

        var byGroup = tree.Filter("مالی");
        Assert.Single(byGroup.Groups);
        Assert.Equal(2, byGroup.Groups[0].Contacts.Count);   // the group name matches, so all its contacts stay

        var byNumber = tree.Filter("۳۰۰");
        Assert.Equal("فناوری", byNumber.Groups.Single().Group.Name);

        Assert.Empty(tree.Filter("ناموجود").Groups);
        Assert.Same(tree, tree.Filter("  "));
    }

    [Fact]
    public void Group_search_filters_only_that_groups_contacts()
    {
        var g = new ContactGroup("مالی", 1);
        var tree = PhoneBookTree.Build([g], [C(g.Id, "علی", ext: "1"), C(g.Id, "سارا", ext: "2")]);
        var contacts = tree.Groups[0].Contacts;
        Assert.Equal(new[] { "سارا" }, PhoneBookTree.FilterContacts(contacts, "سارا").Select(x => x.FullName));
        Assert.Equal(2, PhoneBookTree.FilterContacts(contacts, "").Count);
        // the group name is not searched here (everything in the group already belongs to it)
        Assert.Empty(PhoneBookTree.FilterContacts(contacts, "مالی"));
    }

    [Fact]
    public void Import_reads_columns_cleans_numbers_and_reports_each_bad_line()
    {
        var lines = PhoneBookImportParser.Parse("""
            # comment
            امور مالی | علی رضایی | مدیر مالی | ۲۱۴ | 021-88888888 | | ali@example.ir | طبقه ۲ | کنار آسانسور
            امور مالی | سارا احمدی | | 215
            فناوری | بدون شماره | کارشناس
            | بی‌گروه | | 100
            امور مالی | ایمیل بد | | 7 | | | a@b
            فقط یک ستون

            """);

        Assert.Equal(6, lines.Count);
        var first = lines[0];
        Assert.Null(first.Error);
        Assert.Equal("امور مالی", first.Group);
        Assert.Equal("علی رضایی", first.FullName);
        Assert.Equal("مدیر مالی", first.JobTitle);
        Assert.Equal("214", first.Extension);
        Assert.Equal("021-88888888", first.Phone);
        Assert.Null(first.Mobile);
        Assert.Equal("ali@example.ir", first.Email);
        Assert.Equal("طبقه ۲ | کنار آسانسور", first.Note);   // the note is the last column and keeps its "|"
        Assert.Null(lines[1].Error);
        Assert.Equal("215", lines[1].Extension);
        Assert.Contains("یکی از داخلی", lines[2].Error);
        Assert.Contains("گروه", lines[3].Error);
        Assert.Contains("ایمیل", lines[4].Error);
        Assert.NotNull(lines[5].Error);
        Assert.Empty(PhoneBookImportParser.Parse(null));
        Assert.Equal(new[] { 2, 3, 4, 5, 6, 7 }, lines.Select(x => x.LineNumber).ToArray());
    }

    [Fact]
    public void Sort_orders_by_column_numbers_as_numbers_and_puts_empty_values_last_either_way()
    {
        var g = Guid.NewGuid();
        var a = C(g, "b", ext: "100"); var b = C(g, "a", ext: "9"); var c = C(g, "c", ext: "10");
        var none = C(g, "d", ext: null, mobile: "09120000000");
        var all = new[] { a, b, c, none };

        Assert.Equal(new[] { "a", "b", "c", "d" }, ContactSorter.Sort(all, ContactSortKey.Name, false).Select(x => x.FullName).ToArray());
        Assert.Equal(new[] { "d", "c", "b", "a" }, ContactSorter.Sort(all, ContactSortKey.Name, true).Select(x => x.FullName).ToArray());
        Assert.Equal(new[] { "9", "10", "100", null }, ContactSorter.Sort(all, ContactSortKey.Extension, false).Select(x => x.Extension).ToArray());
        Assert.Equal(new[] { "100", "10", "9", null }, ContactSorter.Sort(all, ContactSortKey.Extension, true).Select(x => x.Extension).ToArray());
        Assert.Equal(all, ContactSorter.Sort(all, ContactSortKey.Default, true));
    }

    [Fact]
    public void Sort_keeps_the_given_order_for_equal_values_and_parses_column_names()
    {
        var g = Guid.NewGuid();
        var x = C(g, "x", title: "same"); var y = C(g, "y", title: "same"); var z = C(g, "z", title: "A");
        Assert.Equal(new[] { "z", "x", "y" }, ContactSorter.Sort([x, y, z], ContactSortKey.JobTitle, false).Select(i => i.FullName).ToArray());
        Assert.Equal(ContactSortKey.Mobile, ContactSorter.Parse("mobile"));
        Assert.Equal(ContactSortKey.Default, ContactSorter.Parse("nonsense"));
        Assert.Equal(ContactSortKey.Default, ContactSorter.Parse("99"));
        Assert.Equal(ContactSortKey.Default, ContactSorter.Parse(null));
    }

    // The admin filters: one group, and on / off (a contact in a switched-off group counts as off).
    private static (PhoneBookTree Tree, ContactGroup Finance, ContactGroup Old, Contact Ali, Contact Sara, Contact Off) AdminTree()
    {
        var finance = new ContactGroup("امور مالی", 1);
        var old = new ContactGroup("واحد قدیمی", 2);
        old.Deactivate();
        var ali = C(finance.Id, "علی");
        var sara = C(finance.Id, "سارا");
        var off = C(finance.Id, "خاموش", order: 3);
        off.Deactivate();
        var inOldGroup = C(old.Id, "در گروه خاموش");
        return (PhoneBookTree.Build([finance, old], [ali, sara, off, inOldGroup], includeInactive: true), finance, old, ali, sara, off);
    }

    [Fact]
    public void Admin_filter_with_nothing_chosen_returns_everything()
    {
        var (tree, _, _, _, _, _) = AdminTree();
        Assert.Same(tree, tree.Restrict(null, null));
    }

    [Fact]
    public void Admin_filter_can_keep_one_group()
    {
        var (tree, finance, _, _, _, _) = AdminTree();
        var only = tree.Restrict(finance.Id, null);
        Assert.Single(only.Groups);
        Assert.Equal(finance.Id, only.Groups[0].Group.Id);
        Assert.Equal(3, only.TotalContacts);
        Assert.Empty(tree.Restrict(Guid.NewGuid(), null).Groups);
    }

    [Fact]
    public void Admin_filter_on_keeps_only_contacts_that_are_on_in_a_group_that_is_on()
    {
        var (tree, _, _, ali, sara, _) = AdminTree();
        var on = tree.Restrict(null, true);
        Assert.Single(on.Groups);
        // the order inside a group depends on the culture's letter order, so only the members are compared
        Assert.Equal(new[] { ali.Id, sara.Id }.Order(), on.Groups[0].Contacts.Select(c => c.Id).Order());
    }

    [Fact]
    public void Admin_filter_off_includes_contacts_of_a_switched_off_group()
    {
        var (tree, finance, old, _, _, off) = AdminTree();
        var offTree = tree.Restrict(null, false);
        Assert.Equal(2, offTree.Groups.Count);
        Assert.Equal([off.Id], offTree.Groups.Single(g => g.Group.Id == finance.Id).Contacts.Select(c => c.Id).ToArray());
        Assert.Single(offTree.Groups.Single(g => g.Group.Id == old.Id).Contacts);
    }

    [Fact]
    public void Admin_filter_keeps_an_empty_group_only_when_its_own_status_matches()
    {
        var on = new ContactGroup("خالی روشن", 1);
        var off = new ContactGroup("خالی خاموش", 2);
        off.Deactivate();
        var tree = PhoneBookTree.Build([on, off], [], includeInactive: true);
        Assert.Equal(on.Id, tree.Restrict(null, true).Groups.Single().Group.Id);
        Assert.Equal(off.Id, tree.Restrict(null, false).Groups.Single().Group.Id);
    }

    [Fact]
    public void Admin_filters_combine_with_the_text_search()
    {
        var (tree, finance, _, ali, _, _) = AdminTree();
        var result = tree.Filter("علی").Restrict(finance.Id, true);
        Assert.Equal([ali.Id], result.Groups.Single().Contacts.Select(c => c.Id).ToArray());
    }

    [Fact]
    public void Database_search_text_makes_letters_uniform_and_writes_digits_in_one_form()
    {
        // Arabic ي and ك become the Persian ی and ک, so a search typed on an Arabic keyboard finds Persian text.
        Assert.Equal("علی کریمی", PhoneBookText.ForDatabase("علي كريمي"));
        // Digits of every kind become Latin digits for one search and Persian digits for the other; half-spaces stay as typed.
        Assert.Equal("کد 12 و 34 می‌خواهم", PhoneBookText.ForDatabase("کد ۱۲ و ٣٤ می‌خواهم"));
        Assert.Equal("کد ۱۲ و ۳۴ می‌خواهم", PhoneBookText.ForDatabasePersian("کد 12 و ٣٤ می‌خواهم"));
        Assert.Equal("", PhoneBookText.ForDatabase(null));
    }
}
