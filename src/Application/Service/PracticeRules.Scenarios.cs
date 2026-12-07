namespace GamaEdtech.Application.Service
{
    /// <summary>
    /// What a practice scenario may hold. The game draws each target and item itself, so only these codes are allowed. See
    /// docs/business/practice-game.md, "Scenarios".
    /// </summary>
    public static partial class PracticeRules
    {
        public const int ScenarioMissionMax = 400;

        public const int ScenarioSuccessMax = 200;

        /// <summary>What the robot fixes or opens with the chosen item.</summary>
        public static IReadOnlyList<string> ScenarioTargets { get; } = ["reactor", "door", "rocket", "portal", "bridge", "cauldron"];

        /// <summary>What the four options turn into.</summary>
        public static IReadOnlyList<string> ScenarioItems { get; } = ["canister", "key", "crystal", "gear", "potion", "battery"];

        /// <summary>The resource key of what is wrong with a scenario, or null when it can be saved.</summary>
        public static string? ScenarioError(string? mission, string? target, string? item, string? success)
        {
            var missionOk = !string.IsNullOrWhiteSpace(mission) && mission.Trim().Length <= ScenarioMissionMax;
            var kindOk = target is not null && ScenarioTargets.Contains(target) && item is not null && ScenarioItems.Contains(item);
            var successOk = (success?.Trim().Length ?? 0) <= ScenarioSuccessMax;
            return (missionOk, kindOk, successOk) switch
            {
                (false, _, _) => "PracticeScenarioMissionInvalid",
                (_, false, _) => "PracticeScenarioKindInvalid",
                (_, _, false) => "PracticeScenarioSuccessTooLong",
                _ => null,
            };
        }
    }
}
