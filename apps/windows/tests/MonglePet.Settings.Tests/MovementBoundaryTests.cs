using System.Text.Json.Nodes;
using MonglePet.Core.Movement;

namespace MonglePet.Settings.Tests;

public sealed class MovementBoundaryTests
{
    private static JsonObject Fixture(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures",name)))!.AsObject();

    [Fact]
    public void SharedV16FixtureMigratesExactlyAndV17RoundTrips()
    {
        var source = Fixture("schema-v16-global-boundary.json");
        var expected = Fixture("schema-v17-global-boundary.expected.json");
        var migrated = AppSettingsMigrator.Migrate(source,16,null).Document;
        Assert.True(JsonNode.DeepEquals(expected,migrated));
        var mapped = AppSettingsDocumentMapper.FromDocument(migrated);
        Assert.Empty(mapped.Issues);
        var roundTrip = AppSettingsDocumentMapper.FromDocument(AppSettingsDocumentMapper.ToDocument(mapped.Settings,migrated));
        Assert.Empty(roundTrip.Issues);
        Assert.Equal(mapped.Settings.GlobalMovementBoundary,roundTrip.Settings.GlobalMovementBoundary);
        Assert.Equal(mapped.Settings.ActivePetInstances,roundTrip.Settings.ActivePetInstances);
        Assert.True(JsonNode.DeepEquals(source["activePetInstances"],migrated["activePetInstances"]));
        Assert.True(JsonNode.DeepEquals(source["behaviorProfiles"],migrated["behaviorProfiles"]));
    }

    [Fact]
    public void WindowsStoreMigrationPreservesPhysicalAreaAndOnlyConvertsOnce()
    {
        string root = Path.Combine(Path.GetTempPath(), "MonglePet-boundary-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root,"settings.json");
            var original = Fixture("schema-v16-global-boundary.json");
            original["activePetInstances"]![0]!["overlay"]!["movementBoundary"]!["normalizedRect"]!["y"] = .1;
            File.WriteAllText(path,original.ToJsonString());
            var store = new AppSettingsStore(path);
            var loaded = store.Load();
            Assert.Equal(AppSettingsLoadSource.Migrated,loaded.Source);
            var rect = loaded.Settings!.Overlay.MovementBoundary.NormalizedRect!;
            Assert.Equal(.3,rect.Y,10);
            var resolved = MovementBoundaryResolver.Resolve(loaded.Settings.Overlay.MovementBoundary,
                [new MovementScreen("display-1",new MovementRect(-1000,100,1000,800))]);
            Assert.Equal(180,resolved[0].WorkArea.Y,8);
            Assert.True(JsonNode.DeepEquals(original["behaviorProfiles"],JsonNode.Parse(File.ReadAllText(path))!["behaviorProfiles"]));
            store.Save(loaded.Settings);
            var reloaded = new AppSettingsStore(path).Load();
            Assert.Equal(rect,reloaded.Settings!.Overlay.MovementBoundary.NormalizedRect);
            Assert.False(reloaded.Settings.GlobalMovementBoundary.IsEnabled);
            Assert.Equal(loaded.Settings.SelectedBehaviorProfile!.ProfileId, reloaded.Settings.SelectedBehaviorProfile!.ProfileId);
            Assert.Equal(loaded.Settings.SelectedBehaviorProfile.Movement, reloaded.Settings.SelectedBehaviorProfile.Movement);
        }
        finally { Directory.Delete(root,true); }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"isEnabled\":true,\"boundary\":{}}")]
    [InlineData("{\"isEnabled\":\"yes\",\"boundary\":{\"mode\":\"allDisplays\"}}")]
    [InlineData("{\"isEnabled\":true,\"boundary\":{\"mode\":\"future\"}}")]
    [InlineData("{\"isEnabled\":true,\"boundary\":{\"mode\":\"customArea\",\"screenIdentifier\":\"display-1\",\"normalizedRect\":{\"x\":0,\"y\":0,\"width\":-1,\"height\":1}}}")]
    public void InvalidGlobalOptionRecoversOnlyThatOption(string invalid)
    {
        var source = Fixture("schema-v17-global-boundary.expected.json");
        var good = AppSettingsDocumentMapper.FromDocument(source).Settings;
        source["globalMovementBoundary"] = JsonNode.Parse(invalid);
        var result = AppSettingsDocumentMapper.FromDocument(source);
        Assert.Equal(GlobalMovementBoundarySettings.Default,result.Settings.GlobalMovementBoundary);
        Assert.Equal(good.ActivePetInstances,result.Settings.ActivePetInstances);
        Assert.Contains(result.Issues,i=>i.Field.StartsWith("globalMovementBoundary"));
        Assert.All(result.Issues,i=>Assert.StartsWith("globalMovementBoundary",i.Field));
    }

    [Fact]
    public void GlobalPolicySurvivesAddCopySelectionAndUnrelatedEditsWithoutOverwritingIndividuals()
    {
        var initial = AppSettingsDocumentMapper.FromDocument(Fixture("schema-v17-global-boundary.expected.json")).Settings;
        var own = initial.Overlay.MovementBoundary;
        var global = new GlobalMovementBoundarySettings(true,new(MovementBoundaryMode.SelectedDisplay,"other",null));
        var settings = initial with { GlobalMovementBoundary = global };
        settings = ActivePetSettingsEditor.AddPetInstance(settings,PetBehaviorKey.BuiltInKey);
        settings = settings.WithSelectedOverlay(settings.Overlay with { Opacity = .6 });
        Assert.Equal(global,settings.GlobalMovementBoundary);
        Assert.All(settings.ActivePetInstances,i=>Assert.Equal(global.Boundary,global.Resolve(i.Overlay)));
        var preserved = settings.ActivePetInstances.Single(i=>i.InstanceId == initial.SelectedPetInstanceId);
        Assert.Equal(own,preserved.Overlay.MovementBoundary);
        Assert.Equal(own,(global with { IsEnabled = false }).Resolve(preserved.Overlay));
        settings = ActivePetSettingsEditor.Select(settings, preserved.InstanceId);
        settings = ActivePetSettingsEditor.AddSamePet(settings, true);
        Assert.Equal(own, settings.Overlay.MovementBoundary);
        settings = ActivePetSettingsEditor.Remove(settings, settings.SelectedPetInstanceId);
        Assert.Equal(global,settings.GlobalMovementBoundary);
    }

    [Fact]
    public void DisconnectedScreenFallsBackAndReconnectionRestoresBottomOriginArea()
    {
        var boundary = new MovementBoundarySettings(MovementBoundaryMode.CustomArea,"portrait",new(.1,.2,.7,.3));
        MovementScreen[] screens = [new("left",new(-1920,0,1920,1040)),new("portrait",new(0,-600,1200,1920))];
        Assert.Equal(screens.Take(1),MovementBoundaryResolver.Resolve(boundary,screens.Take(1).ToArray()));
        Assert.Equal(new MovementRect(120,360,840,576),MovementBoundaryResolver.Resolve(boundary,screens)[0].WorkArea);
    }

    [Fact]
    public void DraftPreservesTinyLegacyAreaUntilEditedAndRevertsExactly()
    {
        var saved = new MovementBoundarySettings(MovementBoundaryMode.CustomArea,"display",new(.99,.99,.005,.005));
        var draft = new MovementBoundaryDraft(saved);
        Assert.Equal(saved,draft.Value); Assert.False(draft.IsDirty);
        foreach (MovementMargin side in Enum.GetValues<MovementMargin>())
        {
            for(int i=0;i<20;i++)
            {
                draft.SetMargin(side,i%2==0?100:0);
                Assert.True(draft.Value.NormalizedRect!.IsValid);
                Assert.True(draft.Value.NormalizedRect.Width >= .05-1e-10);
                Assert.True(draft.Value.NormalizedRect.Height >= .05-1e-10);
            }
        }
        draft.Revert(); Assert.Equal(saved,draft.Value);
        draft.ResetArea(); Assert.Equal(new(0,0,1,1),draft.Value.NormalizedRect);
        draft.SetMargin(MovementMargin.Right,95); Assert.Equal(0,draft.Maximum(MovementMargin.Left));
    }

    [Fact]
    public void CreatorSettingsStayV12AndExcludeAllDeviceBoundaries()
    {
        var settings = AppSettingsDocumentMapper.FromDocument(Fixture("schema-v17-global-boundary.expected.json")).Settings;
        var profile = settings.SelectedBehaviorProfile!;
        var motions = profile.Sequences.SelectMany(s => s.Steps).Select(s=>s.MotionId).Distinct().ToArray();
        byte[] encoded = RecommendedPetProfileCodec.Encode(profile,motions,true,settings.Overlay);
        string json = System.Text.Encoding.UTF8.GetString(encoded);
        Assert.Equal(12,JsonNode.Parse(json)!["schemaVersion"]!.GetValue<int>());
        Assert.DoesNotContain("movementBoundary",json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("screenIdentifier",json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("normalizedRect",json,StringComparison.OrdinalIgnoreCase);
    }
}
