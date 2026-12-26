namespace GamaEdtech.Data.Dto.ApplicationSettings
{
    public sealed class ApplicationSettingsDto
    {
        public int GridPageSize { get; set; } = 10;
        public string? DefaultTimeZoneId { get; set; }
        public long SchoolContributionPoints { get; set; }
        public long SchoolImageContributionPoints { get; set; }
        public long SchoolCommentContributionPoints { get; set; }
        public long PostContributionPoints { get; set; }
        public long PostCommentContributionPoints { get; set; }
        public long SchoolIssuesContributionPoints { get; set; }
        public long RemoveSchoolImageContributionPoints { get; set; }
        public long EasterEggBronzePoints { get; set; } = 1000000;
        public long EasterEggSilverPoints { get; set; } = 3000000;
        public long EasterEggGoldPoints { get; set; } = 6000000;
        public long TestTimeCorrectSubmissionPoints { get; set; } = 10;
        public long TestTimeIncorrectSubmissionPoints { get; set; } = 10;
        public long ExamCorrectTestSubmissionPoints { get; set; } = 1000;
        public long ExamIncorrectTestSubmissionPoints { get; set; } = 1000;
        public string? TicketConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>We received your request<hr><br><br>[BODY]";
        public string? SchoolCommentContributionConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Comment Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been confirmed<br>[COMMENT]";
        public string? PostCommentConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Comment Contribution for [POST_TITLE]([POST_ID]) has been confirmed<br>[COMMENT]";
        public string? SchoolImageContributionConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Image Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been confirmed";
        public string? RemoveSchoolImageContributionConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Remove Image Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been confirmed";
        public string? SchoolContributionConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been confirmed";
        public string? SchoolIssuesContributionConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been confirmed<br>[ISSUES]";
        public string? PostConfirmationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Post Contribution has been confirmed<br>[POST_TITLE]([POST_ID])";
        public string? RegistrationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>welcome to Gamatrain";
        public string? SchoolContributionRejectionEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been rejected<br>[REJECTION_REASON]";
        public string? SchoolImageContributionRejectionEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your Contribution for [SCHOOL_NAME]([SCHOOL_ID]) has been rejected<br>[REJECTION_REASON]";
        public string? InitializeDeletingAccountEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your request has been received and your account will be deleted after 7 days at [DATE]";
        public string? StartDeletingAccountEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>deleting your account has been started at [DATE]";
        public string? FinishedDeletingAccountEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>your account has been deleted at [DATE]";
        public string? AdminTransactionCreationEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>a transaction has been created by admin.<br>[POINTS] Points<br>[DESCRIPTION]<br>Current Balance: [CURRENT_BALANCE]";
        public string? SubscriptionCancelledEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your [PLAN_TITLE] subscription has been set to cancel - you'll keep full access until [DATE], after which it won't renew. You can resume it any time before then.";
        public string? SubscriptionResumedEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your [PLAN_TITLE] subscription has been resumed - it will continue to auto-renew starting [DATE].";
        public string? SubscriptionRefundedEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>We have refunded [AMOUNT] for your [PLAN_TITLE] subscription. The money goes back to the card or account you paid with, usually within 5 to 10 business days.<br><br>[SUBSCRIPTION_NOTE]";
        public string? SubscriptionSwitchedEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your subscription has been switched to [PLAN_TITLE], effective [DATE].";
        public decimal ContentOwnerCommissionPercent { get; set; } = 20;

        // Exam export price multipliers (2026-09-27): an export costs the exam's question count x its format's
        // multiplier, rounded up. Nullable so an admin settings save that omits them keeps the stored value
        // (ModifyApplicationSettingsAsync skips nulls); null when never set means the default (ExamExportPricing).
        public decimal? ExamExportPdfMultiplier { get; set; }
        public decimal? ExamExportWordMultiplier { get; set; }
        public decimal? ExamExportPowerPointMultiplier { get; set; }

        // null when never set means DefaultExamAnalysisPoints.
        public long? ExamAnalysisPoints { get; set; }

        // Gems (plan quota units) one written answer costs to AI-mark (2026-12-24); null when never set means
        // DefaultAiMarkingGemsPerAnswer. See docs/business/exams-and-content.md, "AI marking".
        public int? AiMarkingGemsPerAnswer { get; set; }
        public const int DefaultAiMarkingGemsPerAnswer = 5;

        // Points for an exam review with a comment (ExamReviewService); null when never set means DefaultExamReviewContributionPoints.
        public long? ExamReviewContributionPoints { get; set; }
        public const long DefaultExamReviewContributionPoints = 2;

        /// <summary>
        /// True while an admin has paused the weekly report for everyone; null (never set, or resumed) means it runs. Written
        /// only through <c>admin/weeklyreports/status</c> (one key, IApplicationSettingsService.SetSettingAsync), never by the
        /// general settings form, so saving other settings can't change it. See docs/business/notifications.md, "Weekly report".
        /// </summary>
        public bool? WeeklyReportPaused { get; set; }

        /// <summary>
        /// True while an admin has paused the practice reminder email for everyone; null means it runs. Written only through
        /// <c>admin/practice/reminders/status</c>, never by the general settings form. See docs/business/practice-game.md.
        /// </summary>
        public bool? PracticeRemindersPaused { get; set; }
        public const long DefaultExamAnalysisPoints = 100;

        // Checkout recovery offer (2026-10-19): the first-payment discount and how many days the emailed link stays
        // redeemable. Nullable like the multipliers above; null means the default (CheckoutRecoveryPricing).
        public int? CheckoutRecoveryDiscountPercent { get; set; }
        public int? CheckoutRecoveryOfferDays { get; set; }
        /// <summary>The minimum payout request (CommissionPayoutService). Never below MinContentOwnerCommissionPayoutThresholdUsd:
        /// the admin form rejects a lower value and the service raises any stored lower value to it.</summary>
        public decimal ContentOwnerCommissionPayoutThresholdUsd { get; set; } = MinContentOwnerCommissionPayoutThresholdUsd;

        public const decimal MinContentOwnerCommissionPayoutThresholdUsd = 100;

        // Payout emails to the content owner (2026-10-07): when their request is received, and when an admin confirms the
        // transfer. Tokens: [RECEIVER_NAME], [PAYOUT_ID], [AMOUNT] (USD), [DATE], and [TRANSFER_REFERENCE] (paid only).
        public string? CommissionPayoutRequestedEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>We received your payout request #[PAYOUT_ID] for [AMOUNT] USD on [DATE]. We'll review it and email you again once the money has been sent.";
        // Admin 2FA setup email (TwoFactorService.SendSetupEmailCodeAsync). Tokens: [RECEIVER_NAME], [CODE], [MINUTES].
        public string? TwoFactorSetupEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your code to set up two-factor authentication is <b>[CODE]</b>. It expires in [MINUTES] minutes.<br><br>If you didn't start this, someone may have your password: change it now and tell the other admins.";
        // Code a user enters to confirm deleting their account (IdentityService.SendDeleteAccountCodeAsync).
        // Tokens: [RECEIVER_NAME], [CODE], [MINUTES].
        public string? DeleteAccountCodeEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your code to delete your Gamatrain account is <b>[CODE]</b>. It expires in [MINUTES] minutes.<br><br>If you didn't ask to delete your account, ignore this email and change your password.";
        // Code a person enters to confirm their email when signing up (IdentityService.SendRegistrationCodeAsync). Tokens: [CODE], [MINUTES].
        public string? RegistrationCodeEmailTemplate { get; set; } = "Hi there,<br><br>Your code to create your Gamatrain account is <b>[CODE]</b>. It expires in [MINUTES] minutes.<br><br>If you didn't try to sign up, you can ignore this email.";
        // Code a user enters to set a new password (IdentityService.SendPasswordResetCodeAsync). Tokens: [RECEIVER_NAME], [CODE], [MINUTES].
        public string? PasswordResetCodeEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your code to reset your Gamatrain password is <b>[CODE]</b>. It expires in [MINUTES] minutes.<br><br>If you didn't ask to reset your password, ignore this email: your password stays the same.";
        // Code a signed-in user enters to change their password (IdentityService.SendChangePasswordCodeAsync). Tokens: [RECEIVER_NAME], [CODE], [MINUTES].
        public string? ChangePasswordCodeEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your code to change your Gamatrain password is <b>[CODE]</b>. It expires in [MINUTES] minutes.<br><br>If you didn't ask to change your password, don't share this code with anyone, and sign out of the devices you don't recognise.";
        // Code a user enters to sign in without their password (IdentityService.SendLoginCodeAsync). Tokens: [RECEIVER_NAME], [CODE], [MINUTES].
        public string? LoginCodeEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your code to sign in to Gamatrain is <b>[CODE]</b>. It expires in [MINUTES] minutes.<br><br>If you didn't try to sign in, someone may know your email and password: change your password.";
        // To the reporter when staff close their "report a problem" (ContentReportService.SendClosedEmailAsync, 2026-11-26).
        // Tokens: [RECEIVER_NAME], [CONTENT_TITLE], [CONTENT_LINK]. The staff note is never sent.
        public string? ContentReportResolvedEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Thanks for reporting a problem with <a href=\"[CONTENT_LINK]\">[CONTENT_TITLE]</a>. We checked it and fixed it.<br><br>Thanks for helping keep Gamatrain accurate.";
        public string? ContentReportDismissedEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Thanks for reporting a problem with <a href=\"[CONTENT_LINK]\">[CONTENT_TITLE]</a>. We checked it and didn't find anything to change. If the problem is still there, report it again with a few more details.<br><br>Thanks for helping keep Gamatrain accurate.";
        public string? CommissionPayoutPaidEmailTemplate { get; set; } = "Hi [RECEIVER_NAME],<br><br>Your payout #[PAYOUT_ID] for [AMOUNT] USD was sent on [DATE].<br>Transfer reference: [TRANSFER_REFERENCE]";

        // Teacher invite program (2026-10-21, ReferralService, docs/business/referrals.md). Nullable like the multipliers
        // above: null means the default (ReferralTerms). The percent is what a teacher is offered/locks from now on - a
        // teacher who already joined keeps their own locked percent. Offer days: 0 = the offer never expires.
        public decimal? ReferralCommissionPercent { get; set; }
        public int? ReferralOfferValidDays { get; set; }

        // The offer email's subject. Kept neutral on purpose: money wording ("earn 15%") in a subject is a spam signal.
        public string? ReferralOfferEmailSubject { get; set; } = "Teachers are the heart of the Gamatrain community";

        // The offer email sent when a user becomes a teacher. Tokens: [FIRST_NAME], [RECEIVER_NAME] (full name), [PERCENT],
        // [JOIN_LINK], [EXPIRY_DATE] ("20 November 2026", the last day the offered percent can be locked; "no end date" if none).
        // Wording leads with what students get and calls the share a thank-you: teachers dislike "earning from students".
        public string? ReferralOfferEmailTemplate { get; set; } = "Hi [FIRST_NAME],<br><br>Teachers are the heart of the Gamatrain community. When you invite your students, they get free access to past papers, online exams and study tools to prepare with.<br><br>As a thank-you, if any of them later choose a paid plan, you receive <b>[PERCENT]%</b> of it, and that continues for as long as they stay subscribed. Your students pay nothing extra.<br><br>Join the teacher program to lock in your [PERCENT]% rate (offer open until [EXPIRY_DATE]):<br><a href=\"[JOIN_LINK]\">[JOIN_LINK]</a><br><br>You can share your link on any Gamatrain page: the home page, a past paper or a blog post.";
    }
}
