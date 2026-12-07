using OetLearner.Api.Domain;

namespace OetLearner.Api.Security;

/// <summary>
/// Immutable built-in admin role presets. The role list is deliberately kept
/// next to the permission constants so the admin UI and role-assignment API
/// cannot drift from the permissions enforced by authentication policies.
/// </summary>
public sealed record AdminRoleDefinition(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> Permissions);

public static class AdminRoleCatalog
{
    public const string SystemAdmin = "system_admin";
    public const string ContentAuthor = "content_author";
    public const string ContentEditor = "content_editor";
    public const string ClinicalReviewer = "clinical_reviewer";
    public const string LanguageAssessor = "language_assessor";
    public const string Reviewer = "reviewer";
    public const string BillingAdmin = "billing_admin";
    public const string CustomerSupport = "customer_support";
    public const string RefundSpecialist = "refund_specialist";
    public const string CatalogEditor = "catalog_editor";
    public const string SubscriptionManager = "subscription_manager";
    public const string MarketingAnalyst = "marketing_analyst";
    public const string AiccContentEditor = "aicc_content_editor";
    public const string AiccReviewer = "aicc_reviewer";
    public const string WebinarManager = "webinar_manager";
    public const string MockExamManager = "mock_exam_manager";
    public const string MockExamAssessor = "mock_exam_assessor";

    private static readonly IReadOnlyList<AdminRoleDefinition> BuiltInRoleList =
    [
        new(SystemAdmin, "System Admin", "Full system access", AdminPermissions.All.ToArray()),
        new(ContentAuthor, "Content Author", "Question, answer-key, and explicit-variant authoring without candidate-result access", [AdminPermissions.ContentRead, AdminPermissions.ContentWrite]),
        // Retained for existing assignments; new v1.1 assignments should use
        // ContentAuthor so the role name matches the specification.
        new(ContentEditor, "Content Editor", "Content read/write access", [AdminPermissions.ContentRead, AdminPermissions.ContentWrite]),
        new(ClinicalReviewer, "Clinical Reviewer", "Clinical content review without candidate-result access", [AdminPermissions.ContentRead, AdminPermissions.ContentEditorReview]),
        new(LanguageAssessor, "Language Assessor", "Language-quality content review without candidate-result access", [AdminPermissions.ContentRead, AdminPermissions.ContentEditorReview]),
        new(Reviewer, "Reviewer", "Review operations access", [AdminPermissions.ContentRead, AdminPermissions.ReviewOps]),
        new(BillingAdmin, "Billing Admin", "Full billing management (legacy superset)", [AdminPermissions.BillingRead, AdminPermissions.BillingWrite, AdminPermissions.BillingMarkPaidWrite]),
        new(CustomerSupport, "Customer Support", "Ticket-linked, time-limited candidate support access", [AdminPermissions.CustomerSupportRead, AdminPermissions.CustomerSupportWrite]),
        new(RefundSpecialist, "Refund Specialist", "Read billing data and issue refunds / handle disputes only", [AdminPermissions.BillingRead, AdminPermissions.BillingRefundWrite]),
        new(CatalogEditor, "Catalog Editor", "Read billing data and edit plans, add-ons, coupons, wallet tiers, free-tier, score-guarantee", [AdminPermissions.BillingRead, AdminPermissions.BillingCatalogWrite]),
        new(SubscriptionManager, "Subscription Manager", "Read billing data and manage subscriptions + wallet spend only", [AdminPermissions.BillingRead, AdminPermissions.BillingSubscriptionWrite]),
        new(MarketingAnalyst, "Marketing Analyst", "View Marketing Analytics and download the aggregated, privacy-safe exports only", [AdminPermissions.MarketingAnalyticsRead, AdminPermissions.MarketingAnalyticsExport]),
        new(AiccContentEditor, "AI Command Centre Editor", "Generate and edit drafts, run reviews, draft rulebooks and assign existing voices; no approval, publishing or bundle activation", [AdminPermissions.AiccEdit, AdminPermissions.AiccReview]),
        new(AiccReviewer, "AI Command Centre Reviewer", "Run AI Command Centre reviews and comment only", [AdminPermissions.AiccReview]),
        new(WebinarManager, "Webinar Manager", "Run webinars end to end: events, Zoom, emails, registrants, attendance and exports", [AdminPermissions.WebinarsManage, AdminPermissions.WebinarsRegistrants]),
        new(MockExamManager, "Mock Exam Manager", "Run the Mock Exam Centre: products, release mode, content sets, mentors, sittings, invalidation and restoration", [AdminPermissions.MockExamsManage, AdminPermissions.MockExamsAssess]),
        new(MockExamAssessor, "Mock Exam Assessor", "Score and publish personal Writing and real-mentor Speaking Mock assessments only", [AdminPermissions.MockExamsAssess])
    ];

    public static IReadOnlyList<AdminRoleDefinition> BuiltInRoles => BuiltInRoleList;

    public static IReadOnlySet<string> BuiltInRoleIds { get; } =
        BuiltInRoleList.Select(role => role.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static AdminRoleDefinition? Find(string roleId)
        => BuiltInRoleList.FirstOrDefault(role =>
            string.Equals(role.Id, roleId, StringComparison.OrdinalIgnoreCase));
}
