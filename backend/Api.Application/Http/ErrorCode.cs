namespace Api.Http;

/// <summary>
/// The error code catalogue — specification §4.
///
/// <para>Constants rather than strings scattered across the controllers. Five
/// invented error codes once made it into this project's flow diagrams
/// (<c>EMAIL_EXISTS</c> where the catalogue says <c>EMAIL_ALREADY_EXISTS</c>,
/// plus four more) and none of them broke anything — they merely described a
/// system that did not exist. Typing the strings by hand in a controller
/// reopens that gap.</para>
/// </summary>
public static class ErrorCode
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string TokenExpired = "TOKEN_EXPIRED";
    public const string TokenInvalid = "TOKEN_INVALID";
    public const string Forbidden = "FORBIDDEN";
    public const string NotFound = "NOT_FOUND";
    public const string EmailAlreadyExists = "EMAIL_ALREADY_EXISTS";
    public const string ProfileRequired = "PROFILE_REQUIRED";
    public const string OnboardingRequired = "ONBOARDING_REQUIRED";
    public const string OnboardingAlreadyCompleted =
        "ONBOARDING_ALREADY_COMPLETED";
    public const string OnboardingInsufficient = "ONBOARDING_INSUFFICIENT";
    public const string FeedbackNotAllowed = "FEEDBACK_NOT_ALLOWED";
    public const string MealPlanExists = "MEAL_PLAN_EXISTS";
    public const string NoFeasiblePlan = "NO_FEASIBLE_PLAN";
    public const string AccountDisabled = "ACCOUNT_DISABLED";
    public const string AdminRequired = "ADMIN_REQUIRED";
    public const string ResetTokenInvalid = "RESET_TOKEN_INVALID";
    public const string FoodAlreadyExists = "FOOD_ALREADY_EXISTS";
    public const string RuleTooRestrictive = "RULE_TOO_RESTRICTIVE";

    /// <summary>
    /// An administrator tried to lock their own account.
    ///
    /// <para><b>Not in §4's catalogue.</b> §7.11.4 asks for <c>409</c> there
    /// without naming a code, and no existing one fits: this is not a
    /// duplicate, not a missing prerequisite, not a frozen row. It needs its
    /// own string because the admin page's handling is specific — keep the
    /// switch where it is and say who else can do it — and <c>error.code</c>
    /// is what a client branches on.</para>
    /// </summary>
    public const string SelfLockForbidden = "SELF_LOCK_FORBIDDEN";
    public const string RateLimited = "RATE_LIMITED";
    public const string InternalError = "INTERNAL_ERROR";

    /// <summary>
    /// <c>503</c>: the ML service could not be reached, so no recommendation
    /// could be produced. The client shows "try again later".
    ///
    /// <para>Its own code rather than <c>INTERNAL_ERROR</c>, because the
    /// client's answer differs: this one is worth retrying and nothing is
    /// broken on the user's side, while <c>INTERNAL_ERROR</c> is a bug.
    /// Specification §4 does not list it — §8.1 assumed the backend would
    /// quietly fall back to rule-based scoring instead of telling anyone,
    /// and that assumption was dropped deliberately. The catalogue in §4
    /// needs a row for it.</para>
    ///
    /// <para><b>Not</b> for <c>NO_SCOREABLE_CANDIDATE</c> from the ML
    /// service. That is the F1 safety layer reporting that this user may eat
    /// none of the foods, which retrying cannot change; it is
    /// <see cref="RuleTooRestrictive"/> / <see cref="NoFeasiblePlan"/>.</para>
    /// </summary>
    public const string MlUnavailable = "ML_UNAVAILABLE";

    /// <summary>
    /// <c>503</c>: a Google sign-in could not be checked, so nobody was let
    /// in. Signing in with a password still works.
    /// </summary>
    public const string GoogleUnavailable = "GOOGLE_UNAVAILABLE";

    /// <summary>
    /// <c>409</c>: the user asked for a dish not to be suggested, and it is
    /// the last one left in a role some meal cannot be assembled without —
    /// so honouring the request would make a plan impossible to build, not
    /// merely poorer.
    ///
    /// <para>Its own code rather than <see cref="RuleTooRestrictive"/>,
    /// which reports the same shape of dead end arrived at by a <b>medical
    /// rule</b>. The difference matters to the client because the remedy
    /// does: this one is undone by picking a different dish to block, that
    /// one by revisiting a declared condition. Not in §4's catalogue —
    /// neither is the feature.</para>
    /// </summary>
    public const string BlockWouldEmptyMeal = "BLOCK_WOULD_EMPTY_MEAL";

    /// <summary>
    /// <c>503</c>: the language model could not be asked, so the command was
    /// not understood and <b>nothing was written</b>. Separate from
    /// <see cref="MlUnavailable"/>: with this one every screen still works,
    /// only the spoken shortcut does not.
    /// </summary>
    public const string AiUnavailable = "AI_UNAVAILABLE";

    /// <summary>
    /// <c>409</c>: the confirmation is not one this server issued to this
    /// user, has expired, or describes a plan that has changed since. The
    /// client drops the button and lets the user say it again.
    /// </summary>
    public const string ConfirmationInvalid = "CONFIRMATION_INVALID";

    /// <summary>
    /// <c>409</c>: the same confirmation is being carried out right now by
    /// another request. Retrying returns its result.
    /// </summary>
    public const string RequestInProgress = "REQUEST_IN_PROGRESS";
}
