namespace Honua.Console.IntegrationTests.EditorRoundTrips;

// Writes that need no row in the table of editors, each with its reason.
internal static class PageWriteExemptions
{
    public static IReadOnlyDictionary<string, string[]> ByReason { get; } = new Dictionary<string, string[]>
    {
        ["Reads only: a GET, or a query that the server takes as a POST."] =
        [
            "ApprovalInboxPage -> IConsoleApprovalInboxClient.GetInboxAsync",
            "ConsoleApprovalCount -> IConsoleApprovalInboxClient.GetInboxAsync",
            "ConsoleHomeWorkQueue -> IConsoleApprovalInboxClient.GetInboxAsync",
            "DeployRecoveryPanel -> IConsoleProposalsClient.GetAsync",
            "OperateCopilotPage -> IConsoleProposalsClient.ListAsync",
            "OperateDeployPage -> IConsoleDeployApprovalClient.GetOperationAsync",
            "OperateDeployPage -> IConsoleDeployApprovalClient.ListPendingAsync",
            "OperateDeploymentApprovalPanel -> IConsoleDeployApprovalClient.GetOperationAsync",
            "OperateDeploymentApprovalPanel -> IConsoleDeployApprovalClient.OpenSubmitReviewAsync",
            "OperateReleasesPage -> IConsoleDeployApprovalClient.ListPendingAsync",
            "OpsSummaryStrip -> IConsoleApprovalInboxClient.GetInboxAsync",
            "ProposalApprovalPanel -> IConsoleProposalsClient.GetAsync"
        ],
        ["Checks a draft or an item. No stored document is replaced."] =
        [
            "OperateAlertRuleDetailPage -> IOperateAlertRulesDataSource.GetRuleAsync",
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
            "SupportIntakePreflightSection -> IConsoleSupportPortalClient.RunPreflightAsync"
        ],
        ["Makes a new item from what is filled in. The page opens no stored document."] =
        [
            "ConsolePublicationNodeMenu -> IConsoleFolderClient.CreateAsync",
            "FolderManagement -> IConsoleFolderClient.CreateAsync",
            "OperateAccessRolesPage -> IRbacAccessDataSource.CreateRoleAsync",
            "OperateAlertRuleCreatePage -> IOperateAlertRulesDataSource.CreateRuleAsync",
            "OperateApiKeysPage -> IHonuaAdminOperateClient.CreateApiKeyAsync",
            "OperateConnectionNewPage -> IConsoleConnectionCreateOperation.CreateAsync",
            "OperateConnectionObjectStorageNewPage -> IConsoleExportsClient.CreateObjectStorageAsync",
            "OperateConnectionObjectStorageNewPage -> IConsoleExportsClient.GetObjectStorageSetupAsync",
            "OperateDataSecurityPage -> IHonuaAdminOperateClient.CreateFieldMaskPolicyAsync",
            "OperateDataSecurityPage -> IHonuaAdminOperateClient.CreateRlsPolicyAsync",
            "OperateExportNewPage -> IConsoleExportsClient.CreateAsync",
            "OperateIdentityProvidersPage -> IHonuaAdminOperateClient.CreateOidcProviderAsync",
            "OperateOAuthClientsPage -> IHonuaAdminOperateClient.CreateOAuthClientAsync",
            "OperatePublishLayerPage -> IServiceLayerPublishOperation.PublishAsync",
            "OperateScenesPage -> IConsoleSceneClient.GenerateSceneAsync",
            "OperateScenesPage -> IConsoleSceneClient.IngestArchiveAsync",
            "OperateScenesPage -> IConsoleSceneClient.IngestCityGmlAsync",
            "OperateScenesPage -> IConsoleSceneClient.IngestModelAsync",
            "OperateScenesPage -> IConsoleSceneClient.IngestPointCloudAsync",
            "OperateVersionsPage -> IVersionManagementOperation.CreateVersionAsync",
            "PublishWizardWorkspace -> IServiceLayerPublishOperation.PublishAsync",
            "SupportIntakePreflightSection -> IConsoleSupportPortalClient.CreateTicketAsync",
            "SupportPage -> IConsoleSupportTicketClient.CreateTicketAsync"
        ],
        ["Asks for an action, or sets what one control shows. The page sends no copy of a document."] =
        [
            "ConsoleHomeImportAttention -> IHonuaImportReportClient.AcknowledgeAsync",
            "DeployRecoveryPanel -> IConsoleOpsFindingsClient.ProposeAsync",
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
            "StudioFormBuilderPage -> IStudioFormPackageDataSource.PublishAsync",
            "StudioFormBuilderPage -> IStudioFormPackageDataSource.ReopenAsync",
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.ChangePublicationAsync",
            "SupportRemoteSessionBanner -> IConsoleSupportTicketClient.RevokeSessionAsync"
        ],
        ["Fills a table with the rows of a file or a service, and asks before it replaces rows. No document is edited."] =
        [
            "OperateImportFilePage -> IConsoleFileImportOperation.ImportAsync",
            "OperateImportServicePage -> IConsoleServiceImportOperation.StartLayerImportAsync"
        ],
        ["Makes a draft from a workbook. The page says that an existing form's other settings are not copied."] =
        [
            "StudioFormXlsFormImportPanel -> IStudioFormXlsFormDataSource.ImportAsync"
        ],
        ["Stores the document with the code of the page's save, which has a row, and then runs or publishes it."] =
        [
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.DryRunAsync",
            "StudioWorkflowEditorPage -> IStudioWorkflowPackageClient.PublishAsync"
        ],
        ["Not covered yet: an editor of a stored document that still needs a row."] =
        [
            "FolderManagement -> IConsoleFolderClient.UpdateAsync",
            "GoLiveStep -> IServiceConfigurationOperation.UpdateAccessPolicyAsync",
            "GoLiveStep -> IServiceConfigurationOperation.UpdateProtocolsAsync",
            "LayerProtocolsPanel -> IHonuaLayerProtocolsClient.UpdateLayerProtocolsAsync",
            "LayerPublicationFilterPanel -> IHonuaPublicationFilterClient.UpdatePublicationFilterAsync",
            "OperateIdentityProvidersPage -> IHonuaAdminOperateClient.UpdateOidcProviderAsync",
            "OperateSettingsPage -> IConsoleCorsPolicyOperation.SaveCorsPolicyAsync",
            "OperateVersionsPage -> IVersionManagementOperation.AlterVersionAsync",
            "ServerDefaultsPanel -> IConsoleServerSettingsOperation.SaveServerSettingsAsync"
        ]
    };
}
