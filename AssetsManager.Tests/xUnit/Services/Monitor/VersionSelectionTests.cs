using System.Collections.Generic;
using System.Linq;
using Avalonia.Input;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Versions;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor;

public sealed class VersionSelectionTests
{
    [Theory]
    [InlineData(false, 1, 3)]
    [InlineData(false, 3, 1)]
    [InlineData(true, 1, 3)]
    [InlineData(true, 3, 1)]
    public void ShiftSelectsTheVisibleRangeInBothClients(bool isGame, int anchor, int target)
    {
        var model = new ManageVersions(null, null);
        var files = Enumerable.Range(0, 5).Select(index => new VersionFileInfo { FileName = index.ToString() }).ToList();
        (isGame ? model.AllLoLGameClientVersions : model.AllLeagueClientVersions).AddRange(files);

        model.SelectVersion(files, files[anchor], isGame, KeyModifiers.None);
        model.SelectVersion(files, files[target], isGame, KeyModifiers.Shift);

        Assert.Equal(new[] { "1", "2", "3" }, files.Where(file => file.IsSelected).Select(file => file.FileName));
    }

    [Fact]
    public void CtrlShiftAddsARangeAndKeepsTheAnchor()
    {
        var model = new ManageVersions(null, null);
        var files = Enumerable.Range(0, 5).Select(index => new VersionFileInfo { FileName = index.ToString() }).ToList();
        model.AllLeagueClientVersions.AddRange(files);
        model.SelectVersion(files, files[0], false, KeyModifiers.None);
        model.SelectVersion(files, files[2], false, KeyModifiers.Control);
        model.SelectVersion(files, files[4], false, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.Equal(new[] { "0", "2", "3", "4" }, files.Where(file => file.IsSelected).Select(file => file.FileName));

        model.SelectVersion(files, files[3], false, KeyModifiers.Shift);
        Assert.Equal(new[] { "2", "3" }, files.Where(file => file.IsSelected).Select(file => file.FileName));
    }

    [Fact]
    public void ShiftAfterChangingPageUsesTheNewPageAndClearsHiddenSelections()
    {
        var model = new ManageVersions(null, null);
        var files = Enumerable.Range(0, 6).Select(index => new VersionFileInfo { FileName = index.ToString() }).ToList();
        model.AllLeagueClientVersions.AddRange(files);
        var firstPage = files.Take(3).ToList();
        var secondPage = files.Skip(3).ToList();
        model.SelectVersion(firstPage, files[0], false, KeyModifiers.None);

        model.SelectVersion(secondPage, files[4], false, KeyModifiers.Shift);
        Assert.Equal(new[] { "4" }, files.Where(file => file.IsSelected).Select(file => file.FileName));
        model.SelectVersion(secondPage, files[5], false, KeyModifiers.Shift);
        Assert.Equal(new[] { "4", "5" }, files.Where(file => file.IsSelected).Select(file => file.FileName));
    }

    [Fact]
    public void EachClientKeepsItsOwnRangeAnchor()
    {
        var model = new ManageVersions(null, null);
        var client = Enumerable.Range(0, 4).Select(index => new VersionFileInfo { FileName = "client" + index }).ToList();
        var game = Enumerable.Range(0, 4).Select(index => new VersionFileInfo { FileName = "game" + index }).ToList();
        model.AllLeagueClientVersions.AddRange(client);
        model.AllLoLGameClientVersions.AddRange(game);
        model.SelectVersion(client, client[1], false, KeyModifiers.None);
        model.SelectVersion(game, game[0], true, KeyModifiers.Control);

        model.SelectVersion(client, client[3], false, KeyModifiers.Shift);
        Assert.Equal(new[] { "client1", "client2", "client3" }, client.Where(file => file.IsSelected).Select(file => file.FileName));
        Assert.DoesNotContain(game, file => file.IsSelected);
    }

    [Fact]
    public void PlainClickOnSelectedVersionStillDeselectsBothClients()
    {
        var model = new ManageVersions(null, null);
        var client = new VersionFileInfo();
        var game = new VersionFileInfo();
        model.AllLeagueClientVersions.Add(client);
        model.AllLoLGameClientVersions.Add(game);
        model.SelectVersion(model.AllLeagueClientVersions, client, false, KeyModifiers.None);
        model.SelectVersion(model.AllLoLGameClientVersions, game, true, KeyModifiers.Control);

        model.SelectVersion(model.AllLeagueClientVersions, client, false, KeyModifiers.None);

        Assert.False(client.IsSelected);
        Assert.False(game.IsSelected);
    }

    [Fact]
    public void CtrlClickStillTogglesOneVersion()
    {
        var model = new ManageVersions(null, null);
        var files = new[] { new VersionFileInfo(), new VersionFileInfo() };
        model.AllLeagueClientVersions.AddRange(files);
        model.SelectVersion(files, files[0], false, KeyModifiers.None);
        model.SelectVersion(files, files[1], false, KeyModifiers.Control);
        Assert.All(files, file => Assert.True(file.IsSelected));

        model.SelectVersion(files, files[1], false, KeyModifiers.Control);
        Assert.True(files[0].IsSelected);
        Assert.False(files[1].IsSelected);
    }

    [Fact]
    public void PreferredLocaleIsSeparatedFromManualLocalesAndExcludedFromManualCatalog()
    {
        var settings = new AppSettings
        {
            PreferredLocale = "tr_TR",
            DownloadLocales = new List<string> { "en_US", "es_ES", "tr_TR", "ko_KR" }
        };
        var model = new ManageVersions(null, null, settings, _ => { });

        Assert.Equal("tr_TR", model.PreferredLocaleOption.Code);
        Assert.True(model.PreferredLocaleOption.IsPreferred);
        Assert.True(model.PreferredLocaleOption.IsSelected);
        Assert.Equal(new[] { "en_US", "es_ES", "ko_KR" }, model.ManualLocales.Select(l => l.Code));
        Assert.Equal(new[] { "tr_TR", "en_US", "es_ES", "ko_KR" }, model.AvailableLocales.Select(l => l.Code));
        Assert.DoesNotContain(model.FilteredCatalogLocales, l => l.Code == "tr_TR");
    }

    [Fact]
    public void TogglePreferredOnlyModeDeselectsManualsWithoutRemovingThemAndRestoresAll()
    {
        var settings = new AppSettings
        {
            PreferredLocale = "tr_TR",
            DownloadLocales = new List<string> { "en_US", "es_ES", "fr_FR", "tr_TR", "ru_RU" }
        };
        var model = new ManageVersions(null, null, settings, _ => { });

        model.TogglePreferredOnlyMode();

        Assert.Equal(new[] { "tr_TR" }, model.AvailableLocales.Where(l => l.IsSelected).Select(l => l.Code));
        Assert.Equal(new[] { "en_US", "es_ES", "fr_FR", "ru_RU" }, model.ManualLocales.Select(l => l.Code));
        Assert.True(model.ShowAllLocalesAction);
        Assert.Equal("All Saved (5)", model.PreferredToggleLabel);

        model.TogglePreferredOnlyMode();

        Assert.Equal(new[] { "tr_TR", "en_US", "es_ES", "fr_FR", "ru_RU" }, model.AvailableLocales.Where(l => l.IsSelected).Select(l => l.Code));
        Assert.False(model.ShowAllLocalesAction);
        Assert.Equal("Only Preferred", model.PreferredToggleLabel);
    }

    [Fact]
    public void ClearLocalesRemovesOnlyManualLocalesAndKeepsPreferred()
    {
        var settings = new AppSettings
        {
            PreferredLocale = "tr_TR",
            DownloadLocales = new List<string> { "en_US", "tr_TR", "ko_KR" }
        };
        int saveCount = 0;
        var model = new ManageVersions(null, null, settings, _ => saveCount++);

        model.ClearLocales();

        Assert.Empty(model.ManualLocales);
        Assert.False(model.HasManualLocales);
        Assert.Equal("tr_TR", model.PreferredLocaleOption.Code);
        Assert.True(model.PreferredLocaleOption.IsPreferred);
        Assert.True(model.PreferredLocaleOption.IsPinned);
        Assert.True(model.PreferredLocaleOption.IsSelected);
        Assert.Equal(new[] { "tr_TR" }, model.AvailableLocales.Select(l => l.Code));
        Assert.DoesNotContain(model.FilteredCatalogLocales, l => l.IsPinned || l.IsSelected);
        Assert.Empty(settings.DownloadLocales);
        Assert.Equal(1, saveCount);
    }

    [Fact]
    public void SyncPreferredLocalePromotesNewPreferredAndPreservesSavedManualLocales()
    {
        var settings = new AppSettings
        {
            PreferredLocale = "en_US",
            DownloadLocales = new List<string> { "en_US", "es_ES", "de_DE", "tr_TR" }
        };
        var model = new ManageVersions(null, null, settings, _ => { });

        settings.PreferredLocale = "tr_TR";
        model.SyncPreferredLocale();

        Assert.Equal("tr_TR", model.PreferredLocaleOption.Code);
        Assert.True(model.PreferredLocaleOption.IsPreferred);
        Assert.Equal(new[] { "tr_TR" }, model.AvailableLocales.Where(l => l.IsSelected).Select(l => l.Code));
        Assert.Equal(new[] { "es_ES", "de_DE" }, model.ManualLocales.Select(l => l.Code));
        Assert.Equal(new[] { "es_ES", "de_DE" }, settings.DownloadLocales);
        Assert.Equal(new[] { "tr_TR", "es_ES", "de_DE" }, model.AvailableLocales.Select(l => l.Code));
        Assert.DoesNotContain(model.FilteredCatalogLocales, l => l.Code == "tr_TR");
    }
}
