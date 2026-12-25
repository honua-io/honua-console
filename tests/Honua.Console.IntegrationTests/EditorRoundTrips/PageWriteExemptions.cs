namespace Honua.Console.IntegrationTests.EditorRoundTrips;

// Writes that need no row in the table of editors, each with its reason.
internal static class PageWriteExemptions
{
    public static IReadOnlyDictionary<string, string[]> ByReason { get; } = new Dictionary<string, string[]>
    {
        ["Reads only. The server takes the query as a POST."] =
        [
            "ApprovalInboxPage -> IConsoleApprovalInboxClient.GetInboxAsync",
            "ConsoleApprovalCount -> IConsoleApprovalInboxClient.GetInboxAsync",
            "ConsoleHomeWorkQueue -> IConsoleApprovalInboxClient.GetInboxAsync",
            "OperateAlertRuleDetailPage -> IOperateAlertRulesDataSource.GetRuleAsync",
            "OperateConnectionObjectStorageNewPage -> IConsoleExportsClient.GetObjectStorageSetupAsync",
            "OperateCopilotPage -> IConsoleProposalsClient.ListAsync",
            "OperateDeployPage -> IConsoleDeployApprovalClient.ListPendingAsync",
            "OperateDeploymentApprovalPanel -> IConsoleDeployApprovalClient.GetOperationAsync",
            "OperateDeploymentApprovalPanel -> IConsoleDeployApprovalClient.OpenSubmitReviewAsync",
            "OperateReleasesPage -> IConsoleDeployApprovalClient.ListPendingAsync",
            "OpsSummaryStrip -> IConsoleApprovalInboxClient.GetInboxAsync",
            "ProposalApprovalPanel -> IConsoleProposalsClient.GetAsync"
        ],
        ["Checks a draft or a connection. Nothing is stored."] =
        [
            "OperateAlertRuleDetailPage -> IOperateAlertRulesDataSource.TestRuleAsync",
            "OperateConnectionDetailPage -> IConsoleConnectionCreateOperation.TestExistingAsync",
            "OperateConnectionNewPage -> IConsoleConnectionCreateOperation.TestAsync",
            "OperateConnectionObjectStorageNewPage -> IConsoleExportsClient.TestObjectStorageAsync",
            "OperateConnectionsPage -> IConsoleConnectionCreateOperation.TestExistingAsync",
            "OperateIdentityProvidersPage -> IHonuaAdminOperateClient.TestOidcProviderAsync",
            "OperateImportFilePage -> IConsoleFileImportOperation.PreviewAsync",
            "OperateImportServicePage -> IConsoleServiceImportOperation.DiscoverAsync",
            "OperateTemporalPage -> ITemporalCapabilityClient.CreateRollbackPlanAsync",
            "StudioFormBuilderPage -> IStudioFormPackageDataSource.ValidateAsync",
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.DryRunAsync",
            "SupportIntakePreflightSection -> IConsoleSupportPortalClient.RunPreflightAsync"
        ],
        ["Makes a new item. There is no stored document to keep."] =
        [
            "ConsolePublicationNodeMenu -> IConsoleFolderClient.CreateAsync",
            "FolderManagement -> IConsoleFolderClient.CreateAsync",
            "OperateAccessRolesPage -> IRbacAccessDataSource.CreateRoleAsync",
            "OperateAlertRuleCreatePage -> IOperateAlertRulesDataSource.CreateRuleAsync",
            "OperateApiKeysPage -> IHonuaAdminOperateClient.CreateApiKeyAsync",
            "OperateConnectionNewPage -> IConsoleConnectionCreateOperation.CreateAsync",
            "OperateConnectionObjectStorageNewPage -> IConsoleExportsClient.CreateObjectStorageAsync",
            "OperateDataSecurityPage -> IHonuaAdminOperateClient.CreateFieldMaskPolicyAsync",
            "OperateDataSecurityPage -> IHonuaAdminOperateClient.CreateRlsPolicyAsync",
            "OperateExportNewPage -> IConsoleExportsClient.CreateAsync",
            "OperateIdentityProvidersPage -> IHonuaAdminOperateClient.CreateOidcProviderAsync",
            "OperateImportFilePage -> IConsoleFileImportOperation.ImportAsync",
            "OperateImportServicePage -> IConsoleServiceImportOperation.StartLayerImportAsync",
            "OperateOAuthClientsPage -> IHonuaAdminOperateClient.CreateOAuthClientAsync",
            "OperatePublishLayerPage -> IServiceLayerPublishOperation.PublishAsync",
            "OperateScenesPage -> IConsoleSceneClient.IngestPointCloudAsync",
            "OperateVersionsPage -> IVersionManagementOperation.CreateVersionAsync",
            "PublishWizardWorkspace -> IServiceLayerPublishOperation.PublishAsync",
            "StudioFormXlsFormImportPanel -> IStudioFormXlsFormDataSource.ImportAsync",
            "SupportIntakePreflightSection -> IConsoleSupportPortalClient.CreateTicketAsync",
            "SupportPage -> IConsoleSupportTicketClient.CreateTicketAsync"
        ],
        ["Asks for an action on an item by its id. The page sends no copy of the document."] =
        [
            "ConsoleHomeImportAttention -> IHonuaImportReportClient.AcknowledgeAsync",
            "LayerFieldsAndFilterPanel -> IConsoleLayerFilterOperation.ClearFilterAsync",
            "FolderManagement -> IConsoleFolderClient.MoveAsync",
            "LayerFieldsAndFilterPanel -> IConsoleLayerFieldsOperation.SyncSchemaAsync",
            "OperateAlertRuleDetailPage -> IOperateAlertRulesDataSource.SetRuleEnabledAsync",
            "OperateApiKeysPage -> IHonuaAdminOperateClient.RevokeApiKeyAsync",
            "OperateApiKeysPage -> IHonuaAdminOperateClient.RotateApiKeyAsync",
            "OperateCopilotPage -> IConsoleOpsFindingsClient.AcknowledgeAsync",
            "OperateCopilotPage -> IConsoleOpsFindingsClient.ProposeAsync",
            "OperateCopilotPage -> IConsoleOpsAutonomyClient.SetKillSwitchAsync",
            "OperateCopilotPage -> IConsoleOpsAutonomyClient.SetPolicyModeAsync",
            "OperateDeploymentApprovalPanel -> IConsoleOpsFindingsClient.ProposeAsync",
            "OperateDeploymentApprovalPanel -> IConsoleDeployApprovalClient.RollbackAsync",
            "OperateDeploymentApprovalPanel -> IConsoleDeployApprovalClient.SubmitAsync",
            "OperateExportDetailPage -> IConsoleExportsClient.UnpublishAsync",
            "OperateExportsPage -> IConsoleExportsClient.UnpublishAsync",
            "OperateGeoprocessingPage -> IConsoleOperateObservabilityClient.CancelJobAsync",
            "OperateGeoprocessingPage -> IConsoleOperateObservabilityClient.RetryJobAsync",
            "OperateIdentityProvidersPage -> IHonuaAdminOperateClient.UndoOidcProviderChangeAsync",
            "OperatePlatformReleaseConvergeCard -> IConsoleDeployOperationsClient.ConvergeAsync",
            "OperatePublishingPage -> IPublishingWorkspaceDataSource.RollbackAsync",
            "OperateSupportAdvisoriesPage -> IConsoleSupportPortalClient.ApproveTicketAsync",
            "OperateSupportAdvisoriesPage -> IConsoleSupportPortalClient.RevokeAccessAsync",
            "OperateSyncPage -> ITemporalCapabilityClient.ResolveConflictsAsync",
            "OperateTemporalPage -> ITemporalCapabilityClient.ExecuteRollbackAsync",
            "OperateTemporalPage -> ITemporalCapabilityClient.ResolveConflictsAsync",
            "OperateVersionConflictsPage -> IVersionManagementOperation.PostAsync",
            "OperateVersionConflictsPage -> IVersionManagementOperation.ResolveConflictsAsync",
            "OperateVersionsPage -> IVersionManagementOperation.DeleteVersionAsync",
            "OperateVersionsPage -> IVersionManagementOperation.ReconcileAsync",
            "OperationsAlertsPanel -> IConsoleAlertInboxClient.AcknowledgeAlertAsync",
            "OperationsAlertsPanel -> IConsoleAlertInboxClient.ChangeAlertLifecycleAsync",
            "ProposalApprovalPanel -> IConsoleProposalsClient.ApproveAsync",
            "ProposalApprovalPanel -> IConsoleProposalsClient.RejectAsync",
            "ProposalApprovalPanel -> IConsoleOpsAutonomyClient.SetPolicyModeAsync",
            "ShareManagePage -> IShareAccessDataSource.SetEmbedAsync",
            "ShareManagePage -> IShareAccessDataSource.UpdateAccessTierAsync",
            "StudioFormBuilderPage -> IStudioFormPackageDataSource.ReopenAsync",
            "StudioReportBuilderPage -> IStudioReportPublicationDataSource.RollbackAsync",
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.ChangePublicationAsync",
            "SupportRemoteSessionBanner -> IConsoleSupportTicketClient.RevokeSessionAsync"
        ],
        ["RepublishingAReport_WhenItsContentCannotBeRead_IsRefused covers it: the reviewed server does not return report content."] =
        [
            "StudioReportBuilderPage -> IStudioReportPublicationDataSource.PublishAsync"
        ],
        ["Not covered yet: an editor of a stored document that still needs a row."] =
        [
            "FolderManagement -> IConsoleFolderClient.UpdateAsync",
            "GoLiveStep -> IServiceConfigurationOperation.UpdateAccessPolicyAsync",
            "GoLiveStep -> IServiceConfigurationOperation.UpdateProtocolsAsync",
            "LayerFieldsAndFilterPanel -> IConsoleLayerFieldsOperation.SetDomainAsync",
            "OperateIdentityProvidersPage -> IHonuaAdminOperateClient.UpdateOidcProviderAsync",
            "OperateSettingsPage -> IConsoleCorsPolicyOperation.SaveCorsPolicyAsync",
            "OperateVersionsPage -> IVersionManagementOperation.AlterVersionAsync",
            "ServerDefaultsPanel -> IConsoleServerSettingsOperation.SaveServerSettingsAsync",
            "StudioFormBuilderPage -> IStudioFormPackageDataSource.PublishAsync",
            "StudioFormBuilderPage -> IStudioFormPackageDataSource.SaveDraftAsync",
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.PublishAsync",
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.SaveVersionAsync"
        ]
    };
}
