using System.Text.Json.Nodes;
using MonglePet.Core.Behavior;

namespace MonglePet.Settings;

internal sealed record AppSettingsDocumentMappingResult(
    AppSettings Settings,
    IReadOnlyList<SettingsRecoveryIssue> Issues);

internal static class AppSettingsDocumentMapper
{
    public static AppSettingsDocumentMappingResult FromDocument(
        JsonObject document,
        Func<Guid>? settingsIdGenerator = null)
    {
        settingsIdGenerator ??= Guid.NewGuid;
        var issues = new List<SettingsRecoveryIssue>();
        var profileIds = new HashSet<Guid>();
        var instanceIds = new HashSet<Guid>();
        Guid NextId(HashSet<Guid> usedIds)
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                Guid id = settingsIdGenerator();
                if (id != Guid.Empty && usedIds.Add(id))
                {
                    return id;
                }
            }
            throw new InvalidOperationException("A unique settings identifier could not be generated.");
        }

        List<BehaviorProfile> profiles = ReadProfiles(
            document["behaviorProfiles"],
            issues,
            profileIds,
            () => NextId(profileIds));
        List<ActivePetInstance> instances = ReadActivePetInstances(
            document["activePetInstances"],
            profiles,
            issues,
            instanceIds,
            () => NextId(instanceIds),
            () => NextId(profileIds));
        if (instances.Count == 0)
        {
            if (profiles.Count >= AppSettingsLimits.MaximumBehaviorProfiles)
            {
                profiles.RemoveAt(profiles.Count - 1);
            }
            BehaviorProfile profile = BehaviorProfileDefaults.Create(
                PetBehaviorKey.BuiltInKey,
                NextId(profileIds));
            profiles.Add(profile);
            instances.Add(new ActivePetInstance(
                NextId(instanceIds),
                profile.ProfileId,
                profile.PetKey,
                null,
                PetPresentation.Awake,
                OverlaySettings.Default,
                0));
            Invalid("activePetInstances", issues);
        }

        Guid selectedId = ReadOptionalGuid(
            document,
            "selectedPetInstanceID",
            "selectedPetInstanceID",
            issues) is Guid storedSelected &&
            instances.Any(instance => instance.InstanceId == storedSelected)
                ? storedSelected
                : instances[0].InstanceId;
        if (document["selectedPetInstanceID"] is not null &&
            (!TryGuid(document["selectedPetInstanceID"], out Guid candidate) ||
             !instances.Any(instance => instance.InstanceId == candidate)))
        {
            Invalid("selectedPetInstanceID", issues);
        }
        return new AppSettingsDocumentMappingResult(
            new AppSettings(instances, profiles, selectedId) { GlobalMovementBoundary = ReadGlobalBoundary(document["globalMovementBoundary"], issues) },
            issues);
    }

    public static JsonObject ToDocument(AppSettings settings, JsonObject? template)
    {
        Validate(settings);
        JsonObject document = template?.DeepClone().AsObject() ?? new JsonObject();
        document["schemaVersion"] = AppSettingsStore.CurrentSchemaVersion;
        document["globalMovementBoundary"] = new JsonObject
        {
            ["isEnabled"] = settings.GlobalMovementBoundary.IsEnabled,
            ["boundary"] = WriteOverlay(OverlaySettings.Default with { MovementBoundary = settings.GlobalMovementBoundary.Boundary }, null)["movementBoundary"]!.DeepClone(),
        };
        document["selectedPetInstanceID"] = settings.SelectedPetInstanceId.ToString("D");
        document.Remove("selectedPetInstallationID");
        document.Remove("lastUserPresentation");
        document.Remove("overlay");

        var instances = new JsonArray();
        var usedInstanceTemplates = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < settings.ActivePetInstances.Count; index++)
        {
            ActivePetInstance instance = settings.ActivePetInstances[index];
            instances.Add(WriteActivePetInstance(
                instance,
                FindInstanceTemplate(template, instance, index, usedInstanceTemplates)));
        }
        document["activePetInstances"] = instances;

        var profiles = new JsonArray();
        for (int index = 0; index < settings.BehaviorProfiles.Count; index++)
        {
            BehaviorProfile profile = settings.BehaviorProfiles[index];
            profiles.Add(WriteProfile(profile, FindProfileTemplate(template, profile, index)));
        }
        document["behaviorProfiles"] = profiles;
        return document;
    }

    private static OverlaySettings ReadOverlay(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        JsonObject? value = node as JsonObject;
        if (node is not null && value is null)
        {
            Invalid(field, issues);
        }
        value ??= new JsonObject();
        string? screenIdentifier = ReadOptionalIdentifier(
            value,
            "screenIdentifier",
            $"{field}.screenIdentifier",
            issues,
            requireUnmodified: false);
        double originX = ReadFinite(
            value,
            "originX",
            OverlaySettings.Default.OriginX,
            $"{field}.originX",
            issues);
        double originY = ReadFinite(
            value,
            "originY",
            OverlaySettings.Default.OriginY,
            $"{field}.originY",
            issues);
        double width = ReadClamped(
            value,
            "width",
            AppSettingsLimits.MinimumOverlayWidth,
            AppSettingsLimits.MaximumOverlayWidth,
            AppSettingsLimits.DefaultOverlayWidth,
            $"{field}.width",
            issues);
        double opacity = ReadRanged(
            value,
            "opacity",
            AppSettingsLimits.MinimumOverlayOpacity,
            AppSettingsLimits.MaximumOverlayOpacity,
            AppSettingsLimits.DefaultOverlayOpacity,
            $"{field}.opacity",
            issues);
        double pointerOpacity = ReadRanged(
            value,
            "pointerOverlapOpacity",
            AppSettingsLimits.MinimumPointerOverlapOpacity,
            AppSettingsLimits.MaximumPointerOverlapOpacity,
            AppSettingsLimits.DefaultPointerOverlapOpacity,
            $"{field}.pointerOverlapOpacity",
            issues);
        return new OverlaySettings(
            screenIdentifier,
            originX,
            originY,
            width,
            ReadBool(value, "clickThrough", false, $"{field}.clickThrough", issues),
            opacity,
            ReadBool(
                value,
                "pointerOverlapFadeEnabled",
                false,
                $"{field}.pointerOverlapFadeEnabled",
                issues),
            pointerOpacity,
            ReadBool(
                value,
                "pixelArtRendering",
                false,
                $"{field}.pixelArtRendering",
                issues),
            ReadMovementBoundary(value["movementBoundary"], $"{field}.movementBoundary", issues));
    }

    private static GlobalMovementBoundarySettings ReadGlobalBoundary(JsonNode? node, List<SettingsRecoveryIssue> issues)
    {
        const string field = "globalMovementBoundary";
        if (node is not JsonObject value || value["isEnabled"] is not JsonValue enabledValue ||
            !enabledValue.TryGetValue<bool>(out bool enabled) || value["boundary"] is not JsonObject boundaryObject ||
            !TryString(boundaryObject["mode"], out _))
        {
            Invalid(field, issues);
            return GlobalMovementBoundarySettings.Default;
        }
        int count = issues.Count;
        MovementBoundarySettings boundary = ReadMovementBoundary(value["boundary"], field + ".boundary", issues);
        if (issues.Count != count || !ValidBoundary(boundary))
        {
            Invalid(field, issues);
            return GlobalMovementBoundarySettings.Default;
        }
        return new(enabled, boundary);
    }

    private static MovementBoundarySettings ReadMovementBoundary(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return MovementBoundarySettings.Default;
        }
        if (node is not JsonObject value)
        {
            Invalid(field, issues);
            return MovementBoundarySettings.Default;
        }
        MovementBoundaryMode? mode = ReadOptionalEnum(
            value,
            "mode",
            new Dictionary<string, MovementBoundaryMode>(StringComparer.Ordinal)
            {
                ["allDisplays"] = MovementBoundaryMode.AllDisplays,
                ["selectedDisplay"] = MovementBoundaryMode.SelectedDisplay,
                ["customArea"] = MovementBoundaryMode.CustomArea,
            },
            $"{field}.mode",
            issues);
        if (mode is null)
        {
            return MovementBoundarySettings.Default;
        }
        string? screen = ReadOptionalIdentifier(
            value,
            "screenIdentifier",
            $"{field}.screenIdentifier",
            issues,
            requireUnmodified: false);
        NormalizedMovementRect? rect = ReadNormalizedRect(value["normalizedRect"], $"{field}.normalizedRect", issues);
        bool valid = mode switch
        {
            MovementBoundaryMode.AllDisplays => true,
            MovementBoundaryMode.SelectedDisplay => screen is not null,
            MovementBoundaryMode.CustomArea => screen is not null && rect is not null,
            _ => false,
        };
        if (!valid)
        {
            Invalid(field, issues);
            return MovementBoundarySettings.Default;
        }
        return new MovementBoundarySettings(mode.Value, screen, rect);
    }

    private static NormalizedMovementRect? ReadNormalizedRect(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return null;
        }
        if (node is not JsonObject value ||
            !TryDouble(value["x"], out double x) ||
            !TryDouble(value["y"], out double y) ||
            !TryDouble(value["width"], out double width) ||
            !TryDouble(value["height"], out double height))
        {
            Invalid(field, issues);
            return null;
        }
        var rect = new NormalizedMovementRect(x, y, width, height);
        if (!rect.IsValid)
        {
            Invalid(field, issues);
            return null;
        }
        return rect;
    }

    private static List<BehaviorProfile> ReadProfiles(
        JsonNode? node,
        List<SettingsRecoveryIssue> issues,
        HashSet<Guid> usedIds,
        Func<Guid> nextId)
    {
        if (node is null)
        {
            return [];
        }
        if (node is not JsonArray values)
        {
            Invalid("behaviorProfiles", issues);
            return [];
        }
        if (values.Count > AppSettingsLimits.MaximumBehaviorProfiles)
        {
            Truncated("behaviorProfiles", issues);
        }
        var profiles = new List<BehaviorProfile>();
        for (int index = 0; index < Math.Min(values.Count, AppSettingsLimits.MaximumBehaviorProfiles); index++)
        {
            string field = $"behaviorProfiles.{index}";
            if (values[index] is not JsonObject value ||
                !TryReadPetKey(value["petKey"], out PetBehaviorKey key))
            {
                Invalid($"{field}.petKey", issues);
                continue;
            }
            Guid profileId;
            if (!TryGuid(value["profileID"], out Guid storedProfileId) ||
                storedProfileId == Guid.Empty ||
                !usedIds.Add(storedProfileId))
            {
                profileId = nextId();
                Invalid($"{field}.profileID", issues);
            }
            else
            {
                profileId = storedProfileId;
            }
            StationaryBehaviorMode stationaryMode = ReadEnum(
                value,
                "stationaryBehaviorMode",
                new Dictionary<string, StationaryBehaviorMode>(StringComparer.Ordinal)
                {
                    ["fixed"] = StationaryBehaviorMode.Fixed,
                    ["random"] = StationaryBehaviorMode.Random,
                },
                StationaryBehaviorMode.Fixed,
                $"{field}.stationaryBehaviorMode",
                issues);
            IReadOnlyList<BehaviorSequence> sequences = ReadSequences(
                value["sequences"],
                $"{field}.sequences",
                issues);
            var sequenceIds = sequences.Select(sequence => sequence.Id).ToHashSet(StringComparer.Ordinal);
            string? stationary = ReadOptionalIdentifier(
                value,
                "stationarySequenceID",
                $"{field}.stationarySequenceID",
                issues,
                requireUnmodified: false);
            if (stationary is not null && !sequenceIds.Contains(stationary))
            {
                Invalid($"{field}.stationarySequenceID", issues);
                stationary = null;
            }
            IReadOnlyList<string> randomSequenceIds = ReadSequenceReferences(
                value["randomSequenceIDs"],
                sequenceIds,
                $"{field}.randomSequenceIDs",
                issues);
            profiles.Add(new BehaviorProfile(
                profileId,
                key,
                stationaryMode,
                stationary,
                sequences,
                ReadRules(value["automaticRules"], sequenceIds, $"{field}.automaticRules", issues),
                ReadMovement(value["movement"], sequenceIds, $"{field}.movement", issues),
                null,
                ReadSpeech(value["speech"], sequenceIds, $"{field}.speech", issues),
                randomSequenceIds,
                ReadRulePriorityOrder(value["automaticRulePriorityOrder"], $"{field}.automaticRulePriorityOrder", issues),
                ReadOptionalReference(
                    value,
                    "pettingBehaviorID",
                    sequenceIds,
                    $"{field}.pettingBehaviorID",
                    issues)));
        }
        return profiles;
    }

    private static List<ActivePetInstance> ReadActivePetInstances(
        JsonNode? node,
        List<BehaviorProfile> profiles,
        List<SettingsRecoveryIssue> issues,
        HashSet<Guid> usedInstanceIds,
        Func<Guid> nextInstanceId,
        Func<Guid> nextProfileId)
    {
        if (node is not JsonArray values)
        {
            if (node is not null)
            {
                Invalid("activePetInstances", issues);
            }
            return [];
        }
        if (values.Count > AppSettingsLimits.MaximumActivePetInstances)
        {
            Truncated("activePetInstances", issues);
        }

        var profileById = profiles.ToDictionary(profile => profile.ProfileId);
        var claimedProfiles = new HashSet<Guid>();
        var unordered = new List<(ActivePetInstance Instance, int StoredOrder, int FileIndex)>();
        for (int index = 0; index < Math.Min(values.Count, AppSettingsLimits.MaximumActivePetInstances); index++)
        {
            string field = $"activePetInstances.{index}";
            if (values[index] is not JsonObject value ||
                !TryReadPetKey(value["petKey"], out PetBehaviorKey petKey))
            {
                Invalid(field, issues);
                continue;
            }

            Guid instanceId;
            if (!TryGuid(value["instanceID"], out Guid storedInstanceId) ||
                storedInstanceId == Guid.Empty ||
                !usedInstanceIds.Add(storedInstanceId))
            {
                instanceId = nextInstanceId();
                Invalid($"{field}.instanceID", issues);
            }
            else
            {
                instanceId = storedInstanceId;
            }

            BehaviorProfile profile;
            BehaviorProfile? storedProfile = null;
            bool hasStoredProfile = TryGuid(value["behaviorProfileID"], out Guid storedProfileId) &&
                profileById.TryGetValue(storedProfileId, out storedProfile);
            if (!hasStoredProfile)
            {
                if (profiles.Count >= AppSettingsLimits.MaximumBehaviorProfiles)
                {
                    Invalid(field, issues);
                    continue;
                }
                profile = BehaviorProfileDefaults.Create(petKey, nextProfileId());
                profiles.Add(profile);
                profileById[profile.ProfileId] = profile;
                Invalid($"{field}.behaviorProfileID", issues);
            }
            else if (storedProfile!.PetKey != petKey || claimedProfiles.Contains(storedProfile.ProfileId))
            {
                if (profiles.Count >= AppSettingsLimits.MaximumBehaviorProfiles)
                {
                    Invalid(field, issues);
                    continue;
                }
                profile = storedProfile with
                {
                    ProfileId = nextProfileId(),
                    PetKey = petKey,
                };
                profiles.Add(profile);
                profileById[profile.ProfileId] = profile;
                Invalid($"{field}.behaviorProfileID", issues);
            }
            else
            {
                profile = storedProfile;
            }
            claimedProfiles.Add(profile.ProfileId);

            string? nickname = ReadNickname(value["nickname"], $"{field}.nickname", issues);
            PetPresentation presentation = ReadEnum(
                value,
                "presentation",
                new Dictionary<string, PetPresentation>(StringComparer.Ordinal)
                {
                    ["awake"] = PetPresentation.Awake,
                    ["tuckedAway"] = PetPresentation.TuckedAway,
                },
                PetPresentation.Awake,
                $"{field}.presentation",
                issues);
            int storedOrder;
            if (!TryInt(value["displayOrder"], out storedOrder) || storedOrder < 0)
            {
                storedOrder = index;
                Invalid($"{field}.displayOrder", issues);
            }
            unordered.Add((new ActivePetInstance(
                instanceId,
                profile.ProfileId,
                petKey,
                nickname,
                presentation,
                ReadOverlay(value["overlay"], $"{field}.overlay", issues),
                storedOrder), storedOrder, index));
        }

        List<(ActivePetInstance Instance, int StoredOrder, int FileIndex)> ordered = unordered
            .OrderBy(item => item.StoredOrder)
            .ThenBy(item => item.FileIndex)
            .ToList();
        var result = new List<ActivePetInstance>(ordered.Count);
        for (int index = 0; index < ordered.Count; index++)
        {
            if (ordered[index].Instance.DisplayOrder != index)
            {
                Invalid($"activePetInstances.{ordered[index].FileIndex}.displayOrder", issues);
            }
            result.Add(ordered[index].Instance with { DisplayOrder = index });
        }
        return result;
    }

    private static string? ReadNickname(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return null;
        }
        if (!TryString(node, out string value))
        {
            Invalid(field, issues);
            return null;
        }
        string trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            Invalid(field, issues);
            return null;
        }
        int[] elements = System.Globalization.StringInfo.ParseCombiningCharacters(trimmed);
        if (elements.Length > AppSettingsLimits.MaximumPetNicknameLength)
        {
            trimmed = trimmed[..elements[AppSettingsLimits.MaximumPetNicknameLength]];
            Invalid(field, issues);
        }
        else if (!string.Equals(value, trimmed, StringComparison.Ordinal))
        {
            Invalid(field, issues);
        }
        return trimmed;
    }

    private static IReadOnlyList<BehaviorSequence> ReadSequences(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return [];
        }
        if (node is not JsonArray values)
        {
            Invalid(field, issues);
            return [];
        }
        if (values.Count > AppSettingsLimits.MaximumSequences)
        {
            Truncated(field, issues);
        }
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var sequences = new List<BehaviorSequence>();
        foreach (JsonNode? nodeValue in values.Take(AppSettingsLimits.MaximumSequences))
        {
            JsonObject? value = nodeValue as JsonObject;
            if (value is null ||
                !TryNormalizedIdentifier(value["id"], out string id) ||
                !seenIds.Add(id))
            {
                issues.Add(new SettingsRecoveryIssue(
                    SettingsRecoveryKind.DroppedSequence,
                    ReadDisplayValue(value?["id"])));
                continue;
            }
            string stepField = $"{field}.{id}.steps";
            var steps = new List<BehaviorStep>();
            if (value["steps"] is JsonArray storedSteps)
            {
                if (storedSteps.Count > AppSettingsLimits.MaximumStepsPerSequence)
                {
                    Truncated(stepField, issues);
                }
                foreach (JsonNode? stepNode in storedSteps.Take(AppSettingsLimits.MaximumStepsPerSequence))
                {
                    if (stepNode is JsonObject step &&
                        TryNormalizedIdentifier(step["motionID"], out string motionId) &&
                        TryInt(step["repeatCount"], out int repeatCount) &&
                        repeatCount is >= 1 and <= AppSettingsLimits.MaximumRepeatCount)
                    {
                        steps.Add(new BehaviorStep(motionId, repeatCount));
                    }
                    else
                    {
                        Invalid(stepField, issues);
                    }
                }
            }
            else if (value["steps"] is not null)
            {
                Invalid(stepField, issues);
            }
            if (steps.Count == 0)
            {
                issues.Add(new SettingsRecoveryIssue(SettingsRecoveryKind.DroppedSequence, id));
                continue;
            }
            string displayName = id == "__monglepet_default_behavior__" ? "기본" : id;
            if (TryString(value["displayName"], out string storedDisplayName) &&
                !string.IsNullOrWhiteSpace(storedDisplayName))
            {
                displayName = storedDisplayName.Trim();
                if (!string.Equals(displayName, storedDisplayName, StringComparison.Ordinal))
                {
                    Invalid($"{field}.{id}.displayName", issues);
                }
            }
            else if (value["displayName"] is not null)
            {
                Invalid($"{field}.{id}.displayName", issues);
            }
            sequences.Add(new BehaviorSequence(
                id,
                steps,
                ReadBool(value, "repeats", false, $"{field}.{id}.repeats", issues))
            {
                DisplayName = displayName,
            });
        }
        return sequences;
    }

    private static IReadOnlyList<string> ReadSequenceReferences(
        JsonNode? node,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return [];
        }
        if (node is not JsonArray values)
        {
            Invalid(field, issues);
            return [];
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (JsonNode? value in values)
        {
            if (TryNormalizedIdentifier(value, out string id) && sequenceIds.Contains(id) && seen.Add(id))
            {
                result.Add(id);
            }
            else
            {
                Invalid(field, issues);
            }
        }
        return result;
    }

    private static string? ReadOptionalReference(
        JsonObject value,
        string property,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        string? id = ReadOptionalIdentifier(value, property, field, issues, requireUnmodified: true);
        if (id is null || sequenceIds.Contains(id))
        {
            return id;
        }
        Invalid(field, issues);
        return null;
    }

    private static IReadOnlyList<AutomaticRuleKind> ReadRulePriorityOrder(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return [AutomaticRuleKind.Movement, AutomaticRuleKind.Idle, AutomaticRuleKind.Application];
        }
        var result = new List<AutomaticRuleKind>();
        if (node is JsonArray values)
        {
            foreach (JsonNode? value in values)
            {
                AutomaticRuleKind? kind = value?.GetValue<string?>() switch
                {
                    "movement" => AutomaticRuleKind.Movement,
                    "idle" => AutomaticRuleKind.Idle,
                    "application" => AutomaticRuleKind.Application,
                    _ => null,
                };
                if (kind is { } resolved && !result.Contains(resolved))
                {
                    result.Add(resolved);
                }
                else
                {
                    Invalid(field, issues);
                }
            }
        }
        else if (node is not null)
        {
            Invalid(field, issues);
        }
        foreach (AutomaticRuleKind kind in new[]
                 { AutomaticRuleKind.Movement, AutomaticRuleKind.Idle, AutomaticRuleKind.Application })
        {
            if (!result.Contains(kind))
            {
                result.Add(kind);
                Invalid(field, issues);
            }
        }
        return result;
    }

    private static IReadOnlyList<AutomaticRule> ReadRules(
        JsonNode? node,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return [];
        }
        if (node is not JsonArray values)
        {
            Invalid(field, issues);
            return [];
        }
        if (values.Count > AppSettingsLimits.MaximumAutomaticRules)
        {
            Truncated(field, issues);
        }
        var seenIds = new HashSet<Guid>();
        bool hasIdleRule = false;
        var applicationIds = new HashSet<string>(StringComparer.Ordinal);
        var rules = new List<AutomaticRule>();
        foreach (JsonNode? nodeValue in values.Take(AppSettingsLimits.MaximumAutomaticRules))
        {
            JsonObject? value = nodeValue as JsonObject;
            if (value is null ||
                !TryGuid(value["id"], out Guid id) ||
                !seenIds.Add(id) ||
                !TryNormalizedIdentifier(value["sequenceID"], out string sequenceId))
            {
                issues.Add(new SettingsRecoveryIssue(
                    SettingsRecoveryKind.DroppedRule,
                    ReadDisplayValue(value?["id"])));
                continue;
            }
            bool storedEnabled = ReadBool(value, "isEnabled", false, $"{field}.{id:D}.isEnabled", issues);
            bool enabled = storedEnabled;
            RuleCondition condition;
            if (value["condition"] is not JsonObject storedCondition ||
                !TryString(storedCondition["type"], out string conditionType))
            {
                condition = new RuleCondition.Unsupported("unknown");
                enabled = false;
                Invalid($"{field}.{id:D}.condition", issues);
            }
            else if (string.Equals(conditionType, "application", StringComparison.Ordinal))
            {
                string? applicationId = ReadOptionalIdentifier(
                    storedCondition,
                    "bundleIdentifier",
                    $"{field}.{id:D}.condition.bundleIdentifier",
                    issues,
                    requireUnmodified: false);
                condition = new RuleCondition.Application(applicationId ?? string.Empty);
                enabled &= applicationId is not null;
            }
            else if (string.Equals(conditionType, "idleAtLeast", StringComparison.Ordinal))
            {
                long milliseconds = ReadLong(
                    storedCondition,
                    "milliseconds",
                    0,
                    $"{field}.{id:D}.condition.milliseconds",
                    issues);
                condition = new RuleCondition.IdleAtLeast(milliseconds);
                enabled &= milliseconds is >= 1 and <= AppSettingsLimits.MaximumDurationMilliseconds;
            }
            else
            {
                string unsupportedType = conditionType.Trim();
                if (unsupportedType.Length == 0 || unsupportedType != conditionType)
                {
                    Invalid($"{field}.{id:D}.condition.type", issues);
                    unsupportedType = unsupportedType.Length == 0
                        ? "unknown"
                        : unsupportedType;
                }
                condition = new RuleCondition.Unsupported(unsupportedType);
                enabled = false;
            }
            bool duplicateCondition = condition switch
            {
                RuleCondition.IdleAtLeast when hasIdleRule => true,
                RuleCondition.Application application when
                    !applicationIds.Add(application.ApplicationId) => true,
                _ => false,
            };
            if (duplicateCondition)
            {
                issues.Add(new SettingsRecoveryIssue(
                    SettingsRecoveryKind.DroppedRule,
                    id.ToString("D")));
                continue;
            }
            if (condition is RuleCondition.IdleAtLeast)
            {
                hasIdleRule = true;
            }
            enabled &= sequenceIds.Contains(sequenceId);
            if (storedEnabled && !enabled)
            {
                issues.Add(new SettingsRecoveryIssue(SettingsRecoveryKind.DisabledRule, id.ToString("D")));
            }
            rules.Add(new AutomaticRule(
                id,
                enabled,
                ReadInt(value, "priority", 0, $"{field}.{id:D}.priority", issues),
                condition,
                sequenceId));
        }
        return rules;
    }

    private static PetMovementSettings ReadMovement(
        JsonNode? node,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return PetMovementSettings.Default;
        }
        if (node is not JsonObject value)
        {
            Invalid(field, issues);
            return PetMovementSettings.Default;
        }
        PetMovementMode mode = ReadEnum(
                value,
                "mode",
                new Dictionary<string, PetMovementMode>(StringComparer.Ordinal)
                {
                    ["fixed"] = PetMovementMode.Fixed,
                    ["cursorFollowing"] = PetMovementMode.CursorFollowing,
                    ["freeRoaming"] = PetMovementMode.FreeRoaming,
                    ["cursorAvoiding"] = PetMovementMode.CursorAvoiding,
                },
                PetMovementMode.Fixed,
                $"{field}.mode",
                issues);
        JsonObject followingValue = value["cursorFollowing"] as JsonObject ?? new JsonObject();
        JsonObject roamingValue = value["freeRoaming"] as JsonObject ?? new JsonObject();
        JsonObject avoidingValue = value["cursorAvoiding"] as JsonObject ?? new JsonObject();
        CursorFollowingMovementSettings following = new(
            ReadRanged(followingValue, "speed", 20, 1_000, 160, $"{field}.cursorFollowing.speed", issues),
            ReadRanged(followingValue, "cursorDistance", 0, 512, 96, $"{field}.cursorFollowing.cursorDistance", issues),
            ReadRanged(followingValue, "stopRadius", 0, 128, 16, $"{field}.cursorFollowing.stopRadius", issues),
            ReadBehavior(followingValue["behavior"], sequenceIds, $"{field}.cursorFollowing.behavior", issues));
        FreeRoamingMovementSettings roaming = ReadFreeRoaming(
            roamingValue,
            sequenceIds,
            $"{field}.freeRoaming",
            issues);
        CursorAvoidingIdleBehavior idleBehavior = ReadEnum(
            avoidingValue,
            "idleBehavior",
            new Dictionary<string, CursorAvoidingIdleBehavior>(StringComparer.Ordinal)
            {
                ["stationary"] = CursorAvoidingIdleBehavior.Stationary,
                ["freeRoaming"] = CursorAvoidingIdleBehavior.FreeRoaming,
            },
            CursorAvoidingIdleBehavior.Stationary,
            $"{field}.cursorAvoiding.idleBehavior",
            issues);
        CursorAvoidingMovementSettings avoiding = new(
            idleBehavior,
            ReadRanged(avoidingValue, "detectionDistance", 32, 1_024, 160, $"{field}.cursorAvoiding.detectionDistance", issues),
            ReadRanged(avoidingValue, "speed", 20, 1_000, 320, $"{field}.cursorAvoiding.speed", issues),
            ReadRanged(avoidingValue, "stopRadius", 0, 128, 16, $"{field}.cursorAvoiding.stopRadius", issues),
            ReadBehavior(avoidingValue["behavior"], sequenceIds, $"{field}.cursorAvoiding.behavior", issues),
            ReadFreeRoaming(avoidingValue["idleFreeRoaming"] as JsonObject ?? new JsonObject(), sequenceIds, $"{field}.cursorAvoiding.idleFreeRoaming", issues));
        return new PetMovementSettings(
            mode,
            roaming.Speed,
            following.CursorDistance,
            roaming.StopRadius,
            roaming.DwellMilliseconds,
            roaming.PrefersFrontmostWindow,
            MovementAnimationSettings.Default,
            MovementAnimationSettings.Default,
            ReadEnum(
                avoidingValue,
                "idleBehavior",
                new Dictionary<string, CursorAvoidingIdleBehavior>(StringComparer.Ordinal)
                {
                    ["stationary"] = CursorAvoidingIdleBehavior.Stationary,
                    ["freeRoaming"] = CursorAvoidingIdleBehavior.FreeRoaming,
                },
                CursorAvoidingIdleBehavior.Stationary,
                $"{field}.cursorAvoiding.idleBehavior",
                issues),
            avoiding.DetectionDistance,
            avoiding.Speed,
            MovementAnimationSettings.Default,
            following,
            roaming,
            avoiding);
    }

    private static FreeRoamingMovementSettings ReadFreeRoaming(
        JsonObject value,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        long maximum = ReadRangedLong(value, "dwellMilliseconds", 500, 300_000, 6_000, $"{field}.dwellMilliseconds", issues);
        long minimum = ReadRangedLong(value, "dwellMinimumMilliseconds", 500, maximum, Math.Max(500, maximum / 2), $"{field}.dwellMinimumMilliseconds", issues);
        return new FreeRoamingMovementSettings(
            ReadRanged(value, "speed", 20, 1_000, 160, $"{field}.speed", issues),
            ReadRanged(value, "stopRadius", 0, 128, 16, $"{field}.stopRadius", issues),
            maximum,
            ReadEnum(
                value,
                "dwellMode",
                new Dictionary<string, FreeRoamingDwellMode>(StringComparer.Ordinal)
                {
                    ["fixed"] = FreeRoamingDwellMode.Fixed,
                    ["random"] = FreeRoamingDwellMode.Random,
                    ["behaviorCompletion"] = FreeRoamingDwellMode.BehaviorCompletion,
                },
                FreeRoamingDwellMode.Fixed,
                $"{field}.dwellMode",
                issues),
            minimum,
            ReadBool(value, "prefersFrontmostWindow", true, $"{field}.prefersFrontmostWindow", issues),
            ReadBehavior(value["behavior"], sequenceIds, $"{field}.behavior", issues));
    }

    private static MovementBehaviorSettings ReadBehavior(
        JsonNode? node,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is not JsonObject value)
        {
            if (node is not null) Invalid(field, issues);
            return MovementBehaviorSettings.Default;
        }
        bool directional = ReadBool(value, "usesDirectionalBehaviors", false, $"{field}.usesDirectionalBehaviors", issues);
        bool diagonal = ReadBool(value, "usesDiagonalBehaviors", false, $"{field}.usesDiagonalBehaviors", issues);
        if (diagonal && !directional)
        {
            diagonal = false;
            Invalid($"{field}.usesDiagonalBehaviors", issues);
        }
        JsonObject directions = value["directionBehaviorIDs"] as JsonObject ?? new JsonObject();
        string? Reference(JsonObject parent, string name, string referenceField)
        {
            string? id = ReadOptionalIdentifier(parent, name, referenceField, issues, true);
            if (id is not null && !sequenceIds.Contains(id))
            {
                Invalid(referenceField, issues);
                return null;
            }
            return id;
        }
        string? Direction(string name) => Reference(
            directions,
            name,
            $"{field}.directionBehaviorIDs.{name}");
        return new MovementBehaviorSettings(
            Reference(value, "fallbackBehaviorID", $"{field}.fallbackBehaviorID"),
            directional,
            diagonal,
            new DirectionalBehaviorIds(
                Direction("left"), Direction("right"), Direction("up"), Direction("down"),
                Direction("upLeft"), Direction("upRight"), Direction("downLeft"), Direction("downRight")));
    }

    private static MovementAnimationSettings ReadAnimation(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return MovementAnimationSettings.Default;
        }
        if (node is not JsonObject value)
        {
            Invalid(field, issues);
            return MovementAnimationSettings.Default;
        }
        bool directional = ReadBool(value, "usesDirectionalMotions", false, $"{field}.usesDirectionalMotions", issues);
        bool diagonal = ReadBool(value, "usesDiagonalMotions", false, $"{field}.usesDiagonalMotions", issues);
        if (diagonal && !directional)
        {
            diagonal = false;
            Invalid($"{field}.usesDiagonalMotions", issues);
        }
        JsonObject directions = value["directionMotionIDs"] as JsonObject ?? new JsonObject();
        if (value["directionMotionIDs"] is not null && value["directionMotionIDs"] is not JsonObject)
        {
            Invalid($"{field}.directionMotionIDs", issues);
        }
        string? Motion(string name) => ReadOptionalIdentifier(
            directions,
            name,
            $"{field}.directionMotionIDs.{name}",
            issues,
            requireUnmodified: true);
        return new MovementAnimationSettings(
            ReadOptionalIdentifier(value, "fallbackMotionID", $"{field}.fallbackMotionID", issues, true),
            directional,
            diagonal,
            new DirectionalMotionIds(
                Motion("left"), Motion("right"), Motion("up"), Motion("down"),
                Motion("upLeft"), Motion("upRight"), Motion("downLeft"), Motion("downRight")));
    }

    private static PetSpeechSettings ReadSpeech(
        JsonNode? node,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return PetSpeechSettings.Default;
        }
        if (node is not JsonObject value)
        {
            Invalid(field, issues);
            return PetSpeechSettings.Default;
        }
        return new PetSpeechSettings(
            ReadBool(value, "isEnabled", false, $"{field}.isEnabled", issues),
            ReadBool(value, "periodicIsEnabled", false, $"{field}.periodicIsEnabled", issues),
            ReadRangedLong(value, "periodicIntervalMilliseconds", 5_000, 3_600_000, 60_000, $"{field}.periodicIntervalMilliseconds", issues),
            ReadEnum(
                value,
                "periodicOrder",
                new Dictionary<string, PetSpeechPeriodicOrder>(StringComparer.Ordinal)
                {
                    ["random"] = PetSpeechPeriodicOrder.Random,
                    ["sequential"] = PetSpeechPeriodicOrder.Sequential,
                },
                PetSpeechPeriodicOrder.Random,
                $"{field}.periodicOrder",
                issues),
            ReadEnum(
                value,
                "behaviorChangePolicy",
                new Dictionary<string, PetSpeechBehaviorChangePolicy>(StringComparer.Ordinal)
                {
                    ["dismiss"] = PetSpeechBehaviorChangePolicy.Dismiss,
                    ["keep"] = PetSpeechBehaviorChangePolicy.Keep,
                },
                PetSpeechBehaviorChangePolicy.Dismiss,
                $"{field}.behaviorChangePolicy",
                issues),
            ReadPhrases(value["phrases"], sequenceIds, $"{field}.phrases", issues),
            ReadTheme(value["theme"], $"{field}.theme", issues),
            ReadPlacement(value["placement"], $"{field}.placement", issues));
    }

    private static IReadOnlyList<PetSpeechPhrase> ReadPhrases(
        JsonNode? node,
        ISet<string> sequenceIds,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return [];
        }
        if (node is not JsonArray values)
        {
            Invalid(field, issues);
            return [];
        }
        if (values.Count > AppSettingsLimits.MaximumSpeechPhrases)
        {
            Truncated(field, issues);
        }
        var seenIds = new HashSet<Guid>();
        var phrases = new List<PetSpeechPhrase>();
        for (int index = 0; index < Math.Min(values.Count, AppSettingsLimits.MaximumSpeechPhrases); index++)
        {
            string phraseField = $"{field}.{index}";
            if (values[index] is not JsonObject value ||
                !TryGuid(value["id"], out Guid id) ||
                !seenIds.Add(id) ||
                !TryString(value["text"], out string text) ||
                string.IsNullOrWhiteSpace(text) || text.Trim() != text ||
                AppSettingsLimits.TextLength(text) > AppSettingsLimits.MaximumSpeechTextLength ||
                !TryLong(value["displayDurationMilliseconds"], out long duration) ||
                duration is < 1_000 or > 30_000 ||
                value["trigger"] is not JsonObject trigger ||
                !TryString(trigger["type"], out string type))
            {
                Invalid(phraseField, issues);
                continue;
            }
            PetSpeechTrigger mappedTrigger;
            if (string.Equals(type, "periodic", StringComparison.Ordinal) && trigger["sequenceID"] is null)
            {
                mappedTrigger = new PetSpeechTrigger.Periodic();
            }
            else if (string.Equals(type, "sequence", StringComparison.Ordinal) &&
                TryNormalizedIdentifier(trigger["sequenceID"], out string sequenceId) &&
                sequenceIds.Contains(sequenceId))
            {
                mappedTrigger = new PetSpeechTrigger.Sequence(sequenceId);
            }
            else
            {
                Invalid($"{phraseField}.trigger", issues);
                continue;
            }
            PetSpeechDisplayMode displayMode = ReadEnum(
                value,
                "displayMode",
                new Dictionary<string, PetSpeechDisplayMode>(StringComparer.Ordinal)
                {
                    ["timed"] = PetSpeechDisplayMode.Timed,
                    ["untilNextPhrase"] = PetSpeechDisplayMode.UntilNextPhrase,
                },
                PetSpeechDisplayMode.Timed,
                $"{phraseField}.displayMode",
                issues);
            phrases.Add(new PetSpeechPhrase(id, text, duration, mappedTrigger, displayMode));
        }
        return phrases;
    }

    private static PetSpeechBubbleTheme ReadTheme(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return PetSpeechBubbleTheme.Default;
        }
        if (node is not JsonObject value)
        {
            Invalid(field, issues);
            return PetSpeechBubbleTheme.Default;
        }
        PetSpeechBubbleColorStyle style = ReadEnum(
            value,
            "colorStyle",
            new Dictionary<string, PetSpeechBubbleColorStyle>(StringComparer.Ordinal)
            {
                ["system"] = PetSpeechBubbleColorStyle.System,
                ["cream"] = PetSpeechBubbleColorStyle.Cream,
                ["midnight"] = PetSpeechBubbleColorStyle.Midnight,
                ["mint"] = PetSpeechBubbleColorStyle.Mint,
                ["peach"] = PetSpeechBubbleColorStyle.Peach,
                ["custom"] = PetSpeechBubbleColorStyle.Custom,
            },
            PetSpeechBubbleColorStyle.System,
            $"{field}.colorStyle",
            issues);
        PetSpeechColor background = ReadColor(
            value["customBackgroundColor"],
            PetSpeechColor.White,
            $"{field}.customBackgroundColor",
            issues);
        PetSpeechColor text = ReadColor(
            value["customTextColor"],
            PetSpeechColor.Black,
            $"{field}.customTextColor",
            issues);
        if (style == PetSpeechBubbleColorStyle.Custom &&
            background.ContrastRatio(text) < AppSettingsLimits.MinimumSpeechBubbleTextContrastRatio)
        {
            text = PetSpeechColor.PreferredTextColor(background);
            Invalid($"{field}.customTextColor", issues);
        }
        return new PetSpeechBubbleTheme(
            style,
            background,
            text,
            ReadRanged(value, "backgroundOpacity", 0.65, 1, 0.96, $"{field}.backgroundOpacity", issues),
            ReadRanged(value, "fontSize", 11, 24, 14, $"{field}.fontSize", issues),
            ReadRanged(value, "contentPadding", 6, 24, 12, $"{field}.contentPadding", issues),
            ReadRanged(value, "cornerRadius", 0, 28, 14, $"{field}.cornerRadius", issues),
            ReadBool(value, "showsTail", false, $"{field}.showsTail", issues),
            ReadEnum(
                value,
                "tailAlignment",
                new Dictionary<string, PetSpeechBubbleTailAlignment>(StringComparer.Ordinal)
                {
                    ["leading"] = PetSpeechBubbleTailAlignment.Leading,
                    ["center"] = PetSpeechBubbleTailAlignment.Center,
                    ["trailing"] = PetSpeechBubbleTailAlignment.Trailing,
                },
                PetSpeechBubbleTailAlignment.Center,
                $"{field}.tailAlignment",
                issues));
    }

    private static PetSpeechColor ReadColor(
        JsonNode? node,
        PetSpeechColor fallback,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return fallback;
        }
        if (node is not JsonObject value ||
            !TryDouble(value["red"], out double red) ||
            !TryDouble(value["green"], out double green) ||
            !TryDouble(value["blue"], out double blue))
        {
            Invalid(field, issues);
            return fallback;
        }
        var color = new PetSpeechColor(red, green, blue);
        if (!color.IsValid)
        {
            Invalid(field, issues);
            return fallback;
        }
        return color;
    }

    private static PetSpeechBubblePlacementSettings ReadPlacement(
        JsonNode? node,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        if (node is null)
        {
            return PetSpeechBubblePlacementSettings.Default;
        }
        if (node is not JsonObject value)
        {
            Invalid(field, issues);
            return PetSpeechBubblePlacementSettings.Default;
        }
        return new PetSpeechBubblePlacementSettings(
            ReadEnum(
                value,
                "preferredPosition",
                new Dictionary<string, PetSpeechBubblePreferredPosition>(StringComparer.Ordinal)
                {
                    ["automatic"] = PetSpeechBubblePreferredPosition.Automatic,
                    ["above"] = PetSpeechBubblePreferredPosition.Above,
                    ["below"] = PetSpeechBubblePreferredPosition.Below,
                },
                PetSpeechBubblePreferredPosition.Automatic,
                $"{field}.preferredPosition",
                issues),
            ReadClamped(value, "horizontalOffset", -160, 160, 0, $"{field}.horizontalOffset", issues),
            ReadClamped(value, "gap", 0, 64, 8, $"{field}.gap", issues));
    }

    private static JsonObject WriteActivePetInstance(
        ActivePetInstance value,
        JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["instanceID"] = value.InstanceId.ToString("D");
        result["behaviorProfileID"] = value.BehaviorProfileId.ToString("D");
        result["petKey"] = WritePetKey(value.PetKey, template?["petKey"] as JsonObject);
        result["nickname"] = value.Nickname;
        result["presentation"] = value.Presentation == PetPresentation.Awake
            ? "awake"
            : "tuckedAway";
        result["overlay"] = WriteOverlay(value.Overlay, template?["overlay"] as JsonObject);
        result["displayOrder"] = value.DisplayOrder;
        return result;
    }

    private static JsonObject WriteOverlay(OverlaySettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["screenIdentifier"] = value.ScreenIdentifier;
        result["originX"] = value.OriginX;
        result["originY"] = value.OriginY;
        result["width"] = value.Width;
        result["clickThrough"] = value.ClickThrough;
        result["opacity"] = value.Opacity;
        result["pointerOverlapFadeEnabled"] = value.PointerOverlapFadeEnabled;
        result["pointerOverlapOpacity"] = value.PointerOverlapOpacity;
        result["pixelArtRendering"] = value.PixelArtRendering;
        JsonObject? storedBoundary = template?["movementBoundary"] as JsonObject;
        JsonObject boundary = storedBoundary is not null
            ? storedBoundary.DeepClone().AsObject()
            : new JsonObject();
        boundary["mode"] = BoundaryMode(value.MovementBoundary.Mode);
        boundary["screenIdentifier"] = value.MovementBoundary.ScreenIdentifier;
        if (value.MovementBoundary.NormalizedRect is { } rect)
        {
            JsonObject rectResult = storedBoundary?["normalizedRect"] is JsonObject storedRect
                ? storedRect.DeepClone().AsObject()
                : new JsonObject();
            rectResult["x"] = rect.X;
            rectResult["y"] = rect.Y;
            rectResult["width"] = rect.Width;
            rectResult["height"] = rect.Height;
            boundary["normalizedRect"] = rectResult;
        }
        else
        {
            boundary["normalizedRect"] = null;
        }
        result["movementBoundary"] = boundary;
        return result;
    }

    private static JsonObject WriteProfile(BehaviorProfile value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["profileID"] = value.ProfileId.ToString("D");
        result["petKey"] = WritePetKey(value.PetKey, template?["petKey"] as JsonObject);
        result.Remove("mode");
        result.Remove("manualSequenceID");
        result["stationaryBehaviorMode"] = value.StationaryBehaviorMode switch
        {
            StationaryBehaviorMode.Fixed => "fixed",
            _ => "random",
        };
        result["stationarySequenceID"] = value.StationarySequenceId;
        result["randomSequenceIDs"] = new JsonArray(value.RandomSequences
            .Select(id => (JsonNode?)JsonValue.Create(id))
            .ToArray());
        var sequences = new JsonArray();
        foreach (BehaviorSequence sequence in value.Sequences)
        {
            JsonObject sequenceResult = FindObjectByStringId(template?["sequences"], sequence.Id)
                ?.DeepClone().AsObject() ?? new JsonObject();
            sequenceResult["id"] = sequence.Id;
            sequenceResult["displayName"] = sequence.DisplayName;
            var steps = new JsonArray();
            for (int index = 0; index < sequence.Steps.Count; index++)
            {
                BehaviorStep step = sequence.Steps[index];
                JsonObject stepResult = template?["sequences"] is JsonArray storedSequences &&
                    FindObjectByStringId(storedSequences, sequence.Id)?["steps"] is JsonArray storedSteps &&
                    index < storedSteps.Count && storedSteps[index] is JsonObject storedStep
                        ? storedStep.DeepClone().AsObject()
                        : new JsonObject();
                stepResult["motionID"] = step.MotionId;
                stepResult["repeatCount"] = step.RepeatCount;
                stepResult.Remove("durationMilliseconds");
                stepResult.Remove("playbackSpeed");
                steps.Add(stepResult);
            }
            sequenceResult["steps"] = steps;
            sequenceResult["repeats"] = sequence.Repeats;
            sequences.Add(sequenceResult);
        }
        result["sequences"] = sequences;
        var rules = new JsonArray();
        foreach (AutomaticRule rule in value.AutomaticRules)
        {
            JsonObject ruleResult = FindObjectByGuidId(template?["automaticRules"], rule.Id)
                ?.DeepClone().AsObject() ?? new JsonObject();
            ruleResult["id"] = rule.Id.ToString("D");
            ruleResult["isEnabled"] = rule.IsEnabled;
            ruleResult["priority"] = rule.Priority;
            ruleResult["sequenceID"] = rule.SequenceId;
            ruleResult["condition"] = WriteCondition(
                rule.Condition,
                ruleResult["condition"] as JsonObject);
            rules.Add(ruleResult);
        }
        result["automaticRules"] = rules;
        result["automaticRulePriorityOrder"] = new JsonArray(value.RulePriorityOrder
            .Select(kind => JsonValue.Create(kind switch
            {
                AutomaticRuleKind.Movement => "movement",
                AutomaticRuleKind.Idle => "idle",
                _ => "application",
            })).ToArray());
        result["movement"] = WriteMovement(value.Movement, template?["movement"] as JsonObject);
        result["pettingBehaviorID"] = value.EffectivePettingBehaviorId;
        result.Remove("pettingMotionID");
        result["speech"] = WriteSpeech(value.Speech, template?["speech"] as JsonObject);
        return result;
    }

    private static JsonObject WriteMovement(PetMovementSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["mode"] = value.Mode switch
        {
            PetMovementMode.Fixed => "fixed",
            PetMovementMode.CursorFollowing => "cursorFollowing",
            PetMovementMode.FreeRoaming => "freeRoaming",
            _ => "cursorAvoiding",
        };
        result["cursorFollowing"] = WriteCursorFollowing(value.CursorFollowing, template?["cursorFollowing"] as JsonObject);
        result["freeRoaming"] = WriteFreeRoaming(value.FreeRoaming, template?["freeRoaming"] as JsonObject);
        result["cursorAvoiding"] = WriteCursorAvoiding(value.CursorAvoiding, template?["cursorAvoiding"] as JsonObject);
        foreach (string legacy in new[] { "speed", "cursorDistance", "stopRadius", "freeRoamingDwellMilliseconds", "randomizesFreeRoamingDwell", "freeRoamingDwellMinimumMilliseconds", "prefersFrontmostWindow", "cursorFollowingAnimation", "cursorFollowingBehavior", "freeRoamingAnimation", "freeRoamingBehavior", "cursorAvoidingIdleBehavior", "cursorAvoidingDetectionDistance", "cursorAvoidingSpeed", "cursorAvoidingAnimation", "cursorAvoidingBehavior" })
        {
            result.Remove(legacy);
        }
        return result;
    }

    private static JsonObject WriteCursorFollowing(CursorFollowingMovementSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["speed"] = value.Speed;
        result["cursorDistance"] = value.CursorDistance;
        result["stopRadius"] = value.StopRadius;
        result["behavior"] = WriteBehavior(value.Behavior, template?["behavior"] as JsonObject);
        return result;
    }

    private static JsonObject WriteFreeRoaming(FreeRoamingMovementSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["speed"] = value.Speed;
        result["stopRadius"] = value.StopRadius;
        result["dwellMilliseconds"] = value.DwellMilliseconds;
        result["dwellMode"] = value.DwellMode switch
        {
            FreeRoamingDwellMode.Fixed => "fixed",
            FreeRoamingDwellMode.Random => "random",
            FreeRoamingDwellMode.BehaviorCompletion => "behaviorCompletion",
            _ => throw InvalidSettings("movement.freeRoaming.dwellMode"),
        };
        result.Remove("randomizesDwell");
        result["dwellMinimumMilliseconds"] = value.DwellMinimumMilliseconds;
        result["prefersFrontmostWindow"] = value.PrefersFrontmostWindow;
        result["behavior"] = WriteBehavior(value.Behavior, template?["behavior"] as JsonObject);
        return result;
    }

    private static JsonObject WriteCursorAvoiding(CursorAvoidingMovementSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["idleBehavior"] = value.IdleBehavior == CursorAvoidingIdleBehavior.Stationary ? "stationary" : "freeRoaming";
        result["detectionDistance"] = value.DetectionDistance;
        result["speed"] = value.Speed;
        result["stopRadius"] = value.StopRadius;
        result["behavior"] = WriteBehavior(value.Behavior, template?["behavior"] as JsonObject);
        result["idleFreeRoaming"] = WriteFreeRoaming(value.IdleFreeRoaming, template?["idleFreeRoaming"] as JsonObject);
        return result;
    }

    private static JsonObject WriteBehavior(MovementBehaviorSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["fallbackBehaviorID"] = value.FallbackBehaviorId;
        result["usesDirectionalBehaviors"] = value.UsesDirectionalBehaviors;
        result["usesDiagonalBehaviors"] = value.UsesDiagonalBehaviors;
        JsonObject directions = template?["directionBehaviorIDs"] is JsonObject stored
            ? stored.DeepClone().AsObject()
            : new JsonObject();
        directions["left"] = value.DirectionBehaviorIds.Left;
        directions["right"] = value.DirectionBehaviorIds.Right;
        directions["up"] = value.DirectionBehaviorIds.Up;
        directions["down"] = value.DirectionBehaviorIds.Down;
        directions["upLeft"] = value.DirectionBehaviorIds.UpLeft;
        directions["upRight"] = value.DirectionBehaviorIds.UpRight;
        directions["downLeft"] = value.DirectionBehaviorIds.DownLeft;
        directions["downRight"] = value.DirectionBehaviorIds.DownRight;
        result["directionBehaviorIDs"] = directions;
        return result;
    }

    private static JsonObject WriteAnimation(MovementAnimationSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["fallbackMotionID"] = value.FallbackMotionId;
        result["usesDirectionalMotions"] = value.UsesDirectionalMotions;
        result["usesDiagonalMotions"] = value.UsesDiagonalMotions;
        JsonObject directions = template?["directionMotionIDs"] is JsonObject storedDirections
            ? storedDirections.DeepClone().AsObject()
            : new JsonObject();
        directions["left"] = value.DirectionMotionIds.Left;
        directions["right"] = value.DirectionMotionIds.Right;
        directions["up"] = value.DirectionMotionIds.Up;
        directions["down"] = value.DirectionMotionIds.Down;
        directions["upLeft"] = value.DirectionMotionIds.UpLeft;
        directions["upRight"] = value.DirectionMotionIds.UpRight;
        directions["downLeft"] = value.DirectionMotionIds.DownLeft;
        directions["downRight"] = value.DirectionMotionIds.DownRight;
        result["directionMotionIDs"] = directions;
        return result;
    }

    private static JsonObject WriteSpeech(PetSpeechSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["isEnabled"] = value.IsEnabled;
        result["periodicIsEnabled"] = value.PeriodicIsEnabled;
        result["periodicIntervalMilliseconds"] = value.PeriodicIntervalMilliseconds;
        result["periodicOrder"] = value.PeriodicOrder == PetSpeechPeriodicOrder.Random ? "random" : "sequential";
        result["behaviorChangePolicy"] = value.BehaviorChangePolicy == PetSpeechBehaviorChangePolicy.Dismiss ? "dismiss" : "keep";
        var phrases = new JsonArray();
        foreach (PetSpeechPhrase phrase in value.Phrases)
        {
            JsonObject phraseResult = FindObjectByGuidId(template?["phrases"], phrase.Id)
                ?.DeepClone().AsObject() ?? new JsonObject();
            phraseResult["id"] = phrase.Id.ToString("D");
            phraseResult["text"] = phrase.Text;
            phraseResult["displayDurationMilliseconds"] = phrase.DisplayDurationMilliseconds;
            phraseResult["displayMode"] = phrase.DisplayMode == PetSpeechDisplayMode.Timed ? "timed" : "untilNextPhrase";
            phraseResult["trigger"] = WriteTrigger(
                phrase.Trigger,
                phraseResult["trigger"] as JsonObject);
            phrases.Add(phraseResult);
        }
        result["phrases"] = phrases;
        result["theme"] = WriteTheme(value.Theme, template?["theme"] as JsonObject);
        result["placement"] = WritePlacement(value.Placement, template?["placement"] as JsonObject);
        return result;
    }

    private static JsonObject WriteTheme(PetSpeechBubbleTheme value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["colorStyle"] = value.ColorStyle.ToString().ToLowerInvariant();
        result["customBackgroundColor"] = WriteColor(
            value.CustomBackgroundColor,
            template?["customBackgroundColor"] as JsonObject);
        result["customTextColor"] = WriteColor(
            value.CustomTextColor,
            template?["customTextColor"] as JsonObject);
        result["backgroundOpacity"] = value.BackgroundOpacity;
        result["fontSize"] = value.FontSize;
        result["contentPadding"] = value.ContentPadding;
        result["cornerRadius"] = value.CornerRadius;
        result["showsTail"] = value.ShowsTail;
        result["tailAlignment"] = value.TailAlignment.ToString().ToLowerInvariant();
        return result;
    }

    private static JsonObject WritePlacement(PetSpeechBubblePlacementSettings value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["preferredPosition"] = value.PreferredPosition.ToString().ToLowerInvariant();
        result["horizontalOffset"] = value.HorizontalOffset;
        result["gap"] = value.Gap;
        return result;
    }

    private static JsonObject WriteColor(PetSpeechColor value, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        result["red"] = value.Red;
        result["green"] = value.Green;
        result["blue"] = value.Blue;
        return result;
    }

    private static JsonObject WritePetKey(PetBehaviorKey key, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        switch (key)
        {
            case PetBehaviorKey.BuiltIn:
                result["type"] = "builtIn";
                result.Remove("installationID");
                break;
            case PetBehaviorKey.Installed installed:
                result["type"] = "installed";
                result["installationID"] = installed.InstallationId.ToString("D");
                break;
            default:
                throw InvalidSettings("behaviorProfiles.petKey");
        }
        return result;
    }

    private static JsonObject WriteCondition(RuleCondition condition, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        switch (condition)
        {
            case RuleCondition.Application application:
                result["type"] = "application";
                result["bundleIdentifier"] = application.ApplicationId;
                result.Remove("milliseconds");
                break;
            case RuleCondition.IdleAtLeast idle:
                result["type"] = "idleAtLeast";
                result["milliseconds"] = idle.Milliseconds;
                result.Remove("bundleIdentifier");
                break;
            case RuleCondition.Unsupported unsupported:
                result["type"] = unsupported.Type;
                result.Remove("bundleIdentifier");
                result.Remove("milliseconds");
                break;
            default:
                throw InvalidSettings("automaticRules.condition");
        }
        return result;
    }

    private static JsonObject WriteTrigger(PetSpeechTrigger trigger, JsonObject? template)
    {
        JsonObject result = template?.DeepClone().AsObject() ?? new JsonObject();
        switch (trigger)
        {
            case PetSpeechTrigger.Periodic:
                result["type"] = "periodic";
                result["sequenceID"] = null;
                break;
            case PetSpeechTrigger.Sequence sequence:
                result["type"] = "sequence";
                result["sequenceID"] = sequence.SequenceId;
                break;
            default:
                throw InvalidSettings("speech.phrases.trigger");
        }
        return result;
    }

    private static void Validate(AppSettings settings)
    {
        if (settings.GlobalMovementBoundary is null || !ValidBoundary(settings.GlobalMovementBoundary.Boundary))
            throw new ArgumentException("Invalid global movement boundary.", nameof(settings));
        if (settings.ActivePetInstances.Count is < 1 or > AppSettingsLimits.MaximumActivePetInstances ||
            settings.BehaviorProfiles.Count is < 1 or > AppSettingsLimits.MaximumBehaviorProfiles)
        {
            throw InvalidSettings("activePetInstances");
        }
        var profileIds = new HashSet<Guid>();
        var profilesById = new Dictionary<Guid, BehaviorProfile>();
        for (int index = 0; index < settings.BehaviorProfiles.Count; index++)
        {
            BehaviorProfile profile = settings.BehaviorProfiles[index];
            string field = $"behaviorProfiles.{index}";
            if (profile.ProfileId == Guid.Empty || !profileIds.Add(profile.ProfileId))
            {
                throw InvalidSettings($"{field}.profileID");
            }
            ValidateProfile(profile, field);
            profilesById[profile.ProfileId] = profile;
        }

        var instanceIds = new HashSet<Guid>();
        var claimedProfileIds = new HashSet<Guid>();
        for (int index = 0; index < settings.ActivePetInstances.Count; index++)
        {
            ActivePetInstance instance = settings.ActivePetInstances[index];
            string field = $"activePetInstances.{index}";
            if (instance.InstanceId == Guid.Empty || !instanceIds.Add(instance.InstanceId) ||
                instance.DisplayOrder != index ||
                instance.Presentation is not (PetPresentation.Awake or PetPresentation.TuckedAway) ||
                !ValidNickname(instance.Nickname) ||
                !profilesById.TryGetValue(instance.BehaviorProfileId, out BehaviorProfile? profile) ||
                profile.PetKey != instance.PetKey ||
                !claimedProfileIds.Add(instance.BehaviorProfileId))
            {
                throw InvalidSettings(field);
            }
            ValidateOverlay(instance.Overlay);
        }
        if (!instanceIds.Contains(settings.SelectedPetInstanceId))
        {
            throw InvalidSettings("selectedPetInstanceID");
        }
    }

    private static void ValidateOverlay(OverlaySettings value)
    {
        if (!ValidOptionalIdentifier(value.ScreenIdentifier) ||
            !double.IsFinite(value.OriginX) || !double.IsFinite(value.OriginY) ||
            !InRange(value.Width, AppSettingsLimits.MinimumOverlayWidth,
                AppSettingsLimits.MaximumOverlayWidth) ||
            !InRange(value.Opacity, 0.1, 1) ||
            !InRange(value.PointerOverlapOpacity, 0.05, 1) ||
            !ValidBoundary(value.MovementBoundary))
        {
            throw InvalidSettings("overlay");
        }
    }

    private static void ValidateProfile(BehaviorProfile value, string field)
    {
        if (!Enum.IsDefined(value.StationaryBehaviorMode) ||
            value.Sequences.Count > 100 || value.AutomaticRules.Count > 100)
        {
            throw InvalidSettings(field);
        }
        var sequenceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (BehaviorSequence sequence in value.Sequences)
        {
            if (!ValidIdentifier(sequence.Id) || !ValidIdentifier(sequence.DisplayName) ||
                !sequenceIds.Add(sequence.Id) ||
                sequence.Steps.Count is < 1 or > 100 ||
                sequence.Steps.Any(step =>
                    !ValidIdentifier(step.MotionId) ||
                    step.RepeatCount is < 1 or > AppSettingsLimits.MaximumRepeatCount))
            {
                throw InvalidSettings($"{field}.sequences");
            }
        }
        if (value.StationarySequenceId is not null && !sequenceIds.Contains(value.StationarySequenceId))
        {
            throw InvalidSettings($"{field}.stationarySequenceID");
        }
        if (value.RandomSequences.Count != value.RandomSequences.Distinct(StringComparer.Ordinal).Count() ||
            value.RandomSequences.Any(id => !sequenceIds.Contains(id)) ||
            value.RulePriorityOrder.Count != 3 ||
            value.RulePriorityOrder.Distinct().Count() != 3 ||
            value.RulePriorityOrder.Any(kind => !Enum.IsDefined(kind)))
        {
            throw InvalidSettings($"{field}.behaviorSelection");
        }
        var ruleIds = new HashSet<Guid>();
        bool hasIdleRule = false;
        var applicationIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (AutomaticRule rule in value.AutomaticRules)
        {
            if (!ruleIds.Add(rule.Id) || !ValidIdentifier(rule.SequenceId) ||
                (rule.IsEnabled && !sequenceIds.Contains(rule.SequenceId)) ||
                !ValidCondition(rule.Condition, rule.IsEnabled) ||
                (rule.Condition is RuleCondition.IdleAtLeast && hasIdleRule) ||
                (rule.Condition is RuleCondition.Application application &&
                    !applicationIds.Add(application.ApplicationId)))
            {
                throw InvalidSettings($"{field}.automaticRules");
            }
            hasIdleRule |= rule.Condition is RuleCondition.IdleAtLeast;
        }
        if (!ValidMovement(value.Movement) ||
            (value.EffectivePettingBehaviorId is { } petting && !sequenceIds.Contains(petting)))
        {
            throw InvalidSettings($"{field}.movement");
        }
        ValidateSpeech(value.Speech, sequenceIds, $"{field}.speech");
    }

    private static bool ValidNickname(string? value) => value is null ||
        (!string.IsNullOrWhiteSpace(value) &&
         value.Trim() == value &&
         AppSettingsLimits.TextLength(value) <= AppSettingsLimits.MaximumPetNicknameLength);

    private static void ValidateSpeech(PetSpeechSettings value, ISet<string> sequenceIds, string field)
    {
        if (!Enum.IsDefined(value.PeriodicOrder) ||
            !Enum.IsDefined(value.BehaviorChangePolicy) ||
            value.Phrases.Count > 100 ||
            value.PeriodicIntervalMilliseconds is < 5_000 or > 3_600_000 ||
            !ValidTheme(value.Theme) || !ValidPlacement(value.Placement))
        {
            throw InvalidSettings(field);
        }
        var ids = new HashSet<Guid>();
        foreach (PetSpeechPhrase phrase in value.Phrases)
        {
            bool validTrigger = phrase.Trigger switch
            {
                PetSpeechTrigger.Periodic => true,
                PetSpeechTrigger.Sequence sequence =>
                    ValidIdentifier(sequence.SequenceId) && sequenceIds.Contains(sequence.SequenceId),
                _ => false,
            };
            if (!ids.Add(phrase.Id) || string.IsNullOrWhiteSpace(phrase.Text) ||
                phrase.Text.Trim() != phrase.Text ||
                AppSettingsLimits.TextLength(phrase.Text) > 120 ||
                phrase.DisplayDurationMilliseconds is < 1_000 or > 30_000 ||
                !Enum.IsDefined(phrase.DisplayMode) ||
                !validTrigger)
            {
                throw InvalidSettings($"{field}.phrases");
            }
        }
    }

    private static bool ValidMovement(PetMovementSettings value) =>
        Enum.IsDefined(value.Mode) &&
        InRange(value.CursorFollowing.Speed, 20, 1_000) &&
        InRange(value.CursorFollowing.CursorDistance, 0, 512) &&
        InRange(value.CursorFollowing.StopRadius, 0, 128) &&
        ValidBehavior(value.CursorFollowing.Behavior) &&
        ValidFreeRoaming(value.FreeRoaming) &&
        Enum.IsDefined(value.CursorAvoiding.IdleBehavior) &&
        InRange(value.CursorAvoiding.DetectionDistance, 32, 1_024) &&
        InRange(value.CursorAvoiding.Speed, 20, 1_000) &&
        InRange(value.CursorAvoiding.StopRadius, 0, 128) &&
        ValidBehavior(value.CursorAvoiding.Behavior) &&
        ValidFreeRoaming(value.CursorAvoiding.IdleFreeRoaming);

    private static bool ValidFreeRoaming(FreeRoamingMovementSettings value) =>
        InRange(value.Speed, 20, 1_000) && InRange(value.StopRadius, 0, 128) &&
        Enum.IsDefined(value.DwellMode) &&
        value.DwellMilliseconds is >= 500 and <= 300_000 &&
        value.DwellMinimumMilliseconds is >= 500 &&
        value.DwellMinimumMilliseconds <= value.DwellMilliseconds &&
        ValidBehavior(value.Behavior);

    private static bool ValidBehavior(MovementBehaviorSettings value) =>
        (!value.UsesDiagonalBehaviors || value.UsesDirectionalBehaviors) &&
        ValidOptionalIdentifier(value.FallbackBehaviorId) &&
        value.DirectionBehaviorIds.All.All(ValidOptionalIdentifier);

    private static bool ValidAnimation(MovementAnimationSettings value) =>
        (!value.UsesDiagonalMotions || value.UsesDirectionalMotions) &&
        ValidOptionalIdentifier(value.FallbackMotionId) &&
        value.DirectionMotionIds.All.All(ValidOptionalIdentifier);

    private static bool ValidTheme(PetSpeechBubbleTheme value) =>
        Enum.IsDefined(value.ColorStyle) && Enum.IsDefined(value.TailAlignment) &&
        value.CustomBackgroundColor.IsValid && value.CustomTextColor.IsValid &&
        InRange(value.BackgroundOpacity, 0.65, 1) && InRange(value.FontSize, 11, 24) &&
        InRange(value.ContentPadding, 6, 24) && InRange(value.CornerRadius, 0, 28) &&
        (value.ColorStyle != PetSpeechBubbleColorStyle.Custom ||
            value.CustomBackgroundColor.ContrastRatio(value.CustomTextColor) >= 4.5);

    private static bool ValidPlacement(PetSpeechBubblePlacementSettings value) =>
        Enum.IsDefined(value.PreferredPosition) &&
        InRange(value.HorizontalOffset, -160, 160) && InRange(value.Gap, 0, 64);

    private static bool ValidBoundary(MovementBoundarySettings value)
    {
        if (!Enum.IsDefined(value.Mode))
        {
            return false;
        }
        bool screenValid = ValidIdentifier(value.ScreenIdentifier);
        bool rectValid = value.NormalizedRect?.IsValid == true;
        return value.Mode switch
        {
            MovementBoundaryMode.AllDisplays =>
                (value.ScreenIdentifier is null || screenValid) &&
                (value.NormalizedRect is null || rectValid),
            MovementBoundaryMode.SelectedDisplay =>
                screenValid && (value.NormalizedRect is null || rectValid),
            MovementBoundaryMode.CustomArea => screenValid && rectValid,
            _ => false,
        };
    }

    private static bool ValidCondition(RuleCondition condition, bool enabled) => condition switch
    {
        RuleCondition.Application application => !enabled || ValidIdentifier(application.ApplicationId),
        RuleCondition.IdleAtLeast idle => !enabled || idle.Milliseconds is >= 1 and <= 86_400_000,
        RuleCondition.Unsupported unsupported => !enabled && ValidIdentifier(unsupported.Type),
        _ => false,
    };

    private static JsonObject? FindInstanceTemplate(
        JsonObject? template,
        ActivePetInstance instance,
        int index,
        HashSet<JsonObject> usedTemplates)
    {
        if (template?["activePetInstances"] is not JsonArray instances)
        {
            return null;
        }
        JsonObject? exact = instances.OfType<JsonObject>().FirstOrDefault(candidate =>
            !usedTemplates.Contains(candidate) &&
            TryGuid(candidate["instanceID"], out Guid id) && id == instance.InstanceId);
        if (exact is not null)
        {
            usedTemplates.Add(exact);
            return exact;
        }
        JsonObject? matchingNickname = instances.OfType<JsonObject>().FirstOrDefault(candidate =>
            !usedTemplates.Contains(candidate) &&
            TryReadPetKey(candidate["petKey"], out PetBehaviorKey key) && key == instance.PetKey &&
            TryString(candidate["nickname"], out string nickname) &&
            string.Equals(nickname.Trim(), instance.Nickname, StringComparison.Ordinal));
        JsonObject? invalidId = instances.OfType<JsonObject>().FirstOrDefault(candidate =>
            !usedTemplates.Contains(candidate) &&
            !TryGuid(candidate["instanceID"], out _) &&
            TryReadPetKey(candidate["petKey"], out PetBehaviorKey key) && key == instance.PetKey);
        JsonObject? matchingKey = instances.OfType<JsonObject>().FirstOrDefault(candidate =>
            !usedTemplates.Contains(candidate) &&
            TryReadPetKey(candidate["petKey"], out PetBehaviorKey key) && key == instance.PetKey);
        JsonObject? fallback = index < instances.Count && instances[index] is JsonObject indexed &&
            !usedTemplates.Contains(indexed)
                ? indexed
                : null;
        JsonObject? result = matchingNickname ?? invalidId ?? matchingKey ?? fallback;
        if (result is not null)
        {
            usedTemplates.Add(result);
        }
        return result;
    }

    private static JsonObject? FindProfileTemplate(
        JsonObject? template,
        BehaviorProfile profile,
        int index)
    {
        if (template?["behaviorProfiles"] is not JsonArray profiles)
        {
            return null;
        }
        JsonObject? exact = profiles.OfType<JsonObject>().FirstOrDefault(candidate =>
            TryGuid(candidate["profileID"], out Guid id) && id == profile.ProfileId);
        if (exact is not null)
        {
            return exact;
        }
        return index < profiles.Count ? profiles[index] as JsonObject : null;
    }

    private static JsonObject? FindObjectByStringId(JsonNode? node, string id) =>
        node is JsonArray values
            ? values.OfType<JsonObject>().FirstOrDefault(value =>
                TryString(value["id"], out string candidate) && candidate == id)
            : null;

    private static JsonObject? FindObjectByGuidId(JsonNode? node, Guid id) =>
        node is JsonArray values
            ? values.OfType<JsonObject>().FirstOrDefault(value =>
                TryGuid(value["id"], out Guid candidate) && candidate == id)
            : null;

    private static bool TryReadPetKey(JsonNode? node, out PetBehaviorKey key)
    {
        key = PetBehaviorKey.BuiltInKey;
        if (node is not JsonObject value || !TryString(value["type"], out string type))
        {
            return false;
        }
        if (string.Equals(type, "builtIn", StringComparison.Ordinal))
        {
            key = PetBehaviorKey.BuiltInKey;
            return true;
        }
        if (string.Equals(type, "installed", StringComparison.Ordinal) &&
            TryGuid(value["installationID"], out Guid installationId))
        {
            key = new PetBehaviorKey.Installed(installationId);
            return true;
        }
        return false;
    }

    private static Guid? ReadOptionalGuid(
        JsonObject value,
        string property,
        string field,
        List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return null;
        }
        if (TryGuid(node, out Guid id))
        {
            return id;
        }
        Invalid(field, issues);
        return null;
    }

    private static string? ReadOptionalIdentifier(
        JsonObject value,
        string property,
        string field,
        List<SettingsRecoveryIssue> issues,
        bool requireUnmodified)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return null;
        }
        if (!TryString(node, out string text))
        {
            Invalid(field, issues);
            return null;
        }
        string trimmed = text.Trim();
        if (trimmed.Length == 0 || (requireUnmodified && trimmed != text))
        {
            Invalid(field, issues);
            return null;
        }
        if (trimmed != text)
        {
            Invalid(field, issues);
        }
        return trimmed;
    }

    private static T ReadEnum<T>(
        JsonObject value,
        string property,
        IReadOnlyDictionary<string, T> values,
        T fallback,
        string field,
        List<SettingsRecoveryIssue> issues) where T : struct
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (TryString(node, out string text) && values.TryGetValue(text, out T result))
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static T? ReadOptionalEnum<T>(
        JsonObject value,
        string property,
        IReadOnlyDictionary<string, T> values,
        string field,
        List<SettingsRecoveryIssue> issues) where T : struct
    {
        JsonNode? node = value[property];
        if (TryString(node, out string text) && values.TryGetValue(text, out T result))
        {
            return result;
        }
        if (node is not null)
        {
            Invalid(field, issues);
        }
        return null;
    }

    private static bool ReadBool(JsonObject value, string property, bool fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (node is JsonValue json && json.TryGetValue(out bool result))
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static int ReadInt(JsonObject value, string property, int fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (TryInt(node, out int result))
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static long ReadLong(JsonObject value, string property, long fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (TryLong(node, out long result))
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static double ReadFinite(JsonObject value, string property, double fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (TryDouble(node, out double result) && double.IsFinite(result))
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static double ReadRanged(JsonObject value, string property, double minimum, double maximum, double fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (TryDouble(node, out double result) && InRange(result, minimum, maximum))
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static long ReadRangedLong(JsonObject value, string property, long minimum, long maximum, long fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (TryLong(node, out long result) && result >= minimum && result <= maximum)
        {
            return result;
        }
        Invalid(field, issues);
        return fallback;
    }

    private static double ReadClamped(JsonObject value, string property, double minimum, double maximum, double fallback, string field, List<SettingsRecoveryIssue> issues)
    {
        JsonNode? node = value[property];
        if (node is null)
        {
            return fallback;
        }
        if (!TryDouble(node, out double result) || !double.IsFinite(result))
        {
            Invalid(field, issues);
            return fallback;
        }
        double clamped = Math.Clamp(result, minimum, maximum);
        if (clamped != result)
        {
            Invalid(field, issues);
        }
        return clamped;
    }

    private static bool TryNormalizedIdentifier(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (!TryString(node, out string text))
        {
            return false;
        }
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }
        value = trimmed;
        return true;
    }

    private static bool TryString(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (node is JsonValue json &&
            json.TryGetValue(out string? candidate) &&
            candidate is not null)
        {
            value = candidate;
            return true;
        }
        return false;
    }

    private static bool TryGuid(JsonNode? node, out Guid value)
    {
        value = default;
        return TryString(node, out string text) && Guid.TryParse(text, out value);
    }

    private static bool TryInt(JsonNode? node, out int value)
    {
        value = default;
        if (node is not JsonValue json)
        {
            return false;
        }
        if (json.TryGetValue(out value))
        {
            return true;
        }
        if (json.TryGetValue(out long longValue) && longValue is >= int.MinValue and <= int.MaxValue)
        {
            value = (int)longValue;
            return true;
        }
        return false;
    }

    private static bool TryLong(JsonNode? node, out long value)
    {
        value = default;
        if (node is not JsonValue json)
        {
            return false;
        }
        if (json.TryGetValue(out value))
        {
            return true;
        }
        if (json.TryGetValue(out int intValue))
        {
            value = intValue;
            return true;
        }
        return false;
    }

    private static bool TryDouble(JsonNode? node, out double value)
    {
        value = default;
        if (node is not JsonValue json)
        {
            return false;
        }
        if (json.TryGetValue(out value))
        {
            return true;
        }
        if (json.TryGetValue(out long longValue))
        {
            value = longValue;
            return true;
        }
        if (json.TryGetValue(out int intValue))
        {
            value = intValue;
            return true;
        }
        if (json.TryGetValue(out decimal decimalValue))
        {
            value = (double)decimalValue;
            return true;
        }
        return false;
    }

    private static bool ValidIdentifier(string? value) =>
        value is not null && value.Length > 0 && value.Trim() == value;

    private static bool ValidOptionalIdentifier(string? value) =>
        value is null || ValidIdentifier(value);

    private static bool InRange(double value, double minimum, double maximum) =>
        double.IsFinite(value) && value >= minimum && value <= maximum;

    private static string BoundaryMode(MovementBoundaryMode mode) => mode switch
    {
        MovementBoundaryMode.AllDisplays => "allDisplays",
        MovementBoundaryMode.SelectedDisplay => "selectedDisplay",
        _ => "customArea",
    };

    private static string ReadDisplayValue(JsonNode? node) =>
        TryString(node, out string value) ? value : "unknown";

    private static void Invalid(string field, List<SettingsRecoveryIssue> issues) =>
        issues.Add(new SettingsRecoveryIssue(SettingsRecoveryKind.InvalidField, field));

    private static void Truncated(string field, List<SettingsRecoveryIssue> issues) =>
        issues.Add(new SettingsRecoveryIssue(SettingsRecoveryKind.TruncatedCollection, field));

    private static AppSettingsException InvalidSettings(string field) =>
        new(AppSettingsError.InvalidSettings, $"저장할 설정 값이 올바르지 않습니다: {field}");
}
