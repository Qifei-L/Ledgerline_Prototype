# Ledgerline 红灯测试总台账（Contract-First TDD Backlog）

所有未实现功能与已证实缺陷均已按“一条一项”固化为严格红灯 xUnit 测试（`Severity=Fail`），生产代码 `src/` 尚未修改。

## 常用筛选命令

```bash
# 1. 仅跑 14 条 P0 必改红灯（跨期冲销 4 + 会计红队 P0 5 + 安全红队 P0 5）
dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "Priority=P0"

# 2. 仅跑 P1 应改红灯（对抗评审 P1 5 + BC/SAP 报表 5）
dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "Priority=P1"

# 3. 按来源分组运行
dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "Source=AdversarialReview"
dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "Source=RustParity&Tier=Tier1"
dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "Source=FrontendAiBenchmark&Tier=Tier1"

# 4. 跳过不需要的条目（后续评审标记方式）
# 将对应测试的 [Fact] 改为 [Fact(Skip = "Deferred: 暂不需要")] 或增加 [Trait("Decision", "Deferred")]
```

## P0 — 跨期冲销真 PG 集成红灯 (4)
文件：`tests/Ledgerline.Tests/BackendCrossPeriodReversalTieTests.cs`（共 4 条）

- [ ] `Ar_CrossPeriodReversal_PreservesJan31Cutoff_And_AppendsReversingSubledgerEntry` `[Priority=P0, Area=BackendCrossPeriodReversalTie]`
- [ ] `Ap_CrossPeriodReversal_PreservesJan31Cutoff_And_AppendsReversingSubledgerEntry` `[Priority=P0, Area=BackendCrossPeriodReversalTie]`
- [ ] `Bank_CrossPeriodReversal_KeepsBankGlReconciliationInBalance_AtBothCutoffs` `[Priority=P0, Area=BackendCrossPeriodReversalTie]`
- [ ] `VatAndExecutiveKpi_CrossPeriodReversal_PreservesHistoricalTaxReturnAndKpis` `[Priority=P0, Area=BackendCrossPeriodReversalTie]`

## 对抗评审 — 会计与审计红队 (8)
文件：`tests/Ledgerline.Tests/AdversarialAuditRedTeamTests.cs`（共 8 条）

- [ ] `SalesByItemReport_MustFilterPostedStatusAndSignCreditMemos` `[Priority=P0, Verdict=Conceded, Area=Reporting]`
- [ ] `CashFlowStatement_MustNotHideUnreconciledDifferenceInForcedPlug` `[Priority=P0, Verdict=Conceded, Area=Reporting]`
- [ ] `InventoryValuationVsExecutiveKpi_MustUseConsistentReversedFilter` `[Priority=P0, Verdict=Conceded, Area=Reporting]`
- [ ] `PeriodTrialBalanceAndGlDetail_MustPreserveCrossPeriodReversalCutoff` `[Priority=P0, Verdict=Conceded, Area=Reporting]`
- [ ] `InventoryReversal_MustNotHardDeleteItemApplicationEntries` `[Priority=P1, Verdict=Conceded, Area=Inventory]`
- [ ] `SubledgerNonGlPostings_MustValidatePostingDateAndPeriodLock` `[Priority=P1, Verdict=Conceded, Area=PeriodLock]`
- [ ] `SalesAndBankPosting_MustConvertForeignCurrencyToLcy` `[Priority=P0, Verdict=Conceded, Area=MultiCurrency]`
- [ ] `DraftDocumentDeletes_MustAcquireBookLockToPreventPostRace` `[Priority=P2, Verdict=Downgraded, Area=Concurrency]`

## 对抗评审 — 安全、UI 与 AI 边界红队 (11)
文件：`tests/Ledgerline.Tests/AdversarialSecurityAndUiRedTeamTests.cs`（共 11 条）

- [ ] `BookCallerResolver_MustEnforce_ReadOnlyApiKeyClaim` `[Priority=P0, Verdict=Conceded, Area=AuthApiKeyScope]`
- [ ] `GatewayAiConfigEndpoints_MustRequireOrgAdmin` `[Priority=P0, Verdict=Conceded, Area=AiGatewayRbac]`
- [ ] `GatewayExcludedPrefixes_MustBlockIamAndKeyManagementRoutes` `[Priority=P0, Verdict=Conceded, Area=AiGatewaySsrf]`
- [ ] `GatewaySaveAiConfig_MustValidateBaseUrlAgainstSsrfAndClearApiKeyOnHostChange` `[Priority=P0, Verdict=Conceded, Area=AiGatewaySsrf]`
- [ ] `TokenSigningKey_MustNotSilentlyFallBackToHardcodedLiteral` `[Priority=P0, Verdict=Conceded, Area=Secrets]`
- [ ] `AuthenticatedUiPostEndpoints_MustNotDisableAntiforgery` `[Priority=P1, Verdict=Downgraded, Area=Csrf]`
- [ ] `GatewayForwardInternalAsync_MustNotTrustRawRequestHostHeader` `[Priority=P1, Verdict=Conceded, Area=GatewayHeaderInjection]`
- [ ] `BackupRestoreUpload_MustEnforceRequestBodySizeLimit` `[Priority=P1, Verdict=Conceded, Area=DoS]`
- [ ] `RazorPages_MustNotBeZeroByteStubs` `[Priority=P2, Verdict=Downgraded, Area=UiRobustness]`
- [ ] `OpenApiEndpoint_MustNotBeExposedUnconditionallyOutsideDevelopment` `[Priority=P2, Verdict=Downgraded, Area=ApiExposure]`
- [ ] `MainLayout_MustNotSilentlyClearLockDateOnError` `[Priority=P2, Verdict=Downgraded, Area=UiAuditability]`

## BC 审计与对账报表覆盖契约 (3 红 + 1 绿基线)
文件：`tests/Ledgerline.Tests/BcAuditReportCoverageContractTests.cs`（共 4 条）

- [ ] `Fail_ExistingBackendAuditAndAnalyticsReports_MustRemainRegisteredInEndpoints` `[Tier=Baseline, Area=BcAuditReports]`
- [ ] `Fail_Goal1_FiveWaySubledgerToGlReconciliation_MustBeImplemented` `[Priority=P1, Area=BcAuditReports]`
- [ ] `Fail_Goal2_TradeAccrualUninvoicedCutoffReports_MustBeImplemented` `[Priority=P1, Area=BcAuditReports]`
- [ ] `Fail_Goal3_SubledgerTrialBalancesAndTaxDetailReports_MustBeImplemented` `[Priority=P1, Area=BcAuditReports]`

## SAP 成本与审计报表覆盖契约 (2 红 + 1 绿基线)
文件：`tests/Ledgerline.Tests/SapAuditAndCostReportContractTests.cs`（共 3 条）

- [ ] `Fail_ExistingCostAndProfitabilityCapabilities_MustRemainRegistered` `[Tier=Baseline, Area=SapCostAndAuditReports]`
- [ ] `Fail_SapGoal1_CostVarianceAndMarginPctReports_MustBeImplemented` `[Priority=P1, Area=SapCostAndAuditReports]`
- [ ] `Fail_SapGoal2_CoreAuditAndHistoricalCutoffReports_MustBeImplemented` `[Priority=P1, Area=SapCostAndAuditReports]`

## Rust 核心账务、防护、税务、汇率与报表差距 (22)
文件：`tests/Ledgerline.Tests/RustCoreAndReportingParityContractTests.cs`（共 22 条）

- [ ] `Tier1_Subledger_DetailedCustomerLedgerEntries_MustExist` `[Tier=Tier1, Area=Subledger]`
- [ ] `Tier1_Subledger_DetailedVendorLedgerEntries_MustExist` `[Tier=Tier1, Area=Subledger]`
- [ ] `Tier1_Subledger_GlEntrySubledgerColumn_MustExist` `[Tier=Tier1, Area=Subledger]`
- [ ] `Tier1_Subledger_CustomerApplicationVoucher_MustExist` `[Tier=Tier1, Area=Subledger]`
- [ ] `Tier1_Subledger_VendorApplicationVoucher_MustExist` `[Tier=Tier1, Area=Subledger]`
- [ ] `Tier1_Reversal_GlReversalLinksAndPairs_MustExist` `[Tier=Tier1, Area=Reversal]`
- [ ] `Tier1_Reversal_GlCorrectionDraftAndPreview_MustExist` `[Tier=Tier1, Area=Reversal]`
- [ ] `Tier1_Reversal_CrossAreaReversalJobs_MustExist` `[Tier=Tier1, Area=Reversal]`
- [ ] `Tier1_DbGuards_BankEntryInsertGuardTrigger_MustExist` `[Tier=Tier1, Area=DbGuards]`
- [ ] `Tier1_DbGuards_BankStatementNoGuardTrigger_MustExist` `[Tier=Tier1, Area=DbGuards]`
- [ ] `Tier1_DbGuards_BankTransferNoGuardTrigger_MustExist` `[Tier=Tier1, Area=DbGuards]`
- [ ] `Tier1_Tax_CheckTaxTiesToGl_MustExist` `[Tier=Tier1, Area=Tax]`
- [ ] `Tier1_Tax_VatStatementCalculation_MustExist` `[Tier=Tier1, Area=Tax]`
- [ ] `Tier1_Currency_AdjustmentRateTable_MustExist` `[Tier=Tier1, Area=Currency]`
- [ ] `Tier1_Currency_FxValuationRevaluationJob_MustExist` `[Tier=Tier1, Area=Currency]`
- [ ] `Tier2_Reporting_DetailTrialBalance_MustExist` `[Tier=Tier2, Area=Reporting]`
- [ ] `Tier2_Reporting_TaxRegistersReport_MustExist` `[Tier=Tier2, Area=Reporting]`
- [ ] `Tier2_Reporting_FormalStatementsLayout_MustExist` `[Tier=Tier2, Area=Reporting]`
- [ ] `Tier2_Output_AmountInWordsAndUiWords_MustExist` `[Tier=Tier2, Area=Output]`
- [ ] `Tier2_Output_CompanyReportTemplates_MustExist` `[Tier=Tier2, Area=Output]`
- [ ] `Tier2_Output_PdfPrintRenderer_MustExist` `[Tier=Tier2, Area=Output]`
- [ ] `Tier2_Output_ReportInboxStorage_MustExist` `[Tier=Tier2, Area=Output]`

## Rust 13 个业务模块深度能力差距 (35)
文件：`tests/Ledgerline.Tests/RustModulesParityContractTests.cs`（共 35 条）

- [ ] `Bank_ClaimsInOtherOpenDrafts_GuardMustExist` `[Tier=Tier1, Area=Bank]`
- [ ] `Bank_CheckStatementPrecision_GuardMustExist` `[Tier=Tier1, Area=Bank]`
- [ ] `Sales_CheckDuplicateExternalDocNo_GuardMustExist` `[Tier=Tier1, Area=Sales]`
- [ ] `Purchases_CheckDuplicateExternalDocNo_GuardMustExist` `[Tier=Tier1, Area=Purchases]`
- [ ] `Assets_MainAssetComponents_AndTotalsMustExist` `[Tier=Tier3, Area=Assets]`
- [ ] `Assets_CountSheet_GenerateAndPostScrapMustExist` `[Tier=Tier3, Area=Assets]`
- [ ] `Assets_Days360Calendar_HelpersMustExist` `[Tier=Tier3, Area=Assets]`
- [ ] `Assets_IndexFixedAsset_RevaluationMustExist` `[Tier=Tier3, Area=Assets]`
- [ ] `Bank_DeduplicateAgainstLedger_MustExist` `[Tier=Tier3, Area=Bank]`
- [ ] `Inventory_TransferRoute_ManagementMustExist` `[Tier=Tier3, Area=Inventory]`
- [ ] `Inventory_UndoTransferShipmentOrReceipt_MustExist` `[Tier=Tier3, Area=Inventory]`
- [ ] `Inventory_BinReplenishment_AndPutAwaySuggestionMustExist` `[Tier=Tier3, Area=Inventory]`
- [ ] `Mfg_SubcontractWorksheet_AndSettlementMustExist` `[Tier=Tier3, Area=Mfg]`
- [ ] `Mfg_PhantomBom_ExplosionMustExist` `[Tier=Tier3, Area=Mfg]`
- [ ] `Mfg_CarryOutPlanningMessages_MustExist` `[Tier=Tier3, Area=Mfg]`
- [ ] `PaymentRecon_OpenDocumentCandidates_MustExist` `[Tier=Tier3, Area=PaymentRecon]`
- [ ] `Pricing_FindBestPriceInUom_MustExist` `[Tier=Tier3, Area=Pricing]`
- [ ] `Pricing_FindBestLineDiscount_MustExist` `[Tier=Tier3, Area=Pricing]`
- [ ] `Projects_IndentProjectTasks_HierarchyMustExist` `[Tier=Tier3, Area=Projects]`
- [ ] `Projects_CalculatedWipPlan_PostingMustExist` `[Tier=Tier3, Area=Projects]`
- [ ] `Purchases_RequisitionWorksheet_LowStockAndCarryOutMustExist` `[Tier=Tier3, Area=Purchases]`
- [ ] `Purchases_GenerateVendorRemittances_MustExist` `[Tier=Tier3, Area=Purchases]`
- [ ] `Resources_CapacityOnDate_AndPriceProfitRecalcMustExist` `[Tier=Tier3, Area=Resources]`
- [ ] `Sales_CombineShipmentsBatch_MustExist` `[Tier=Tier3, Area=Sales]`
- [ ] `Sales_VatRateChange_UtilityMustExist` `[Tier=Tier3, Area=Sales]`
- [ ] `Sales_AssembleToOrder_ShipmentAndUndoMustExist` `[Tier=Tier3, Area=Sales]`
- [ ] `Sales_CreateReturnRelatedDocuments_MustExist` `[Tier=Tier3, Area=Sales]`
- [ ] `Service_SlaDeadlineBoard_EvaluationMustExist` `[Tier=Tier3, Area=Service]`
- [ ] `Service_TroubleshootingGuide_AndFaultDiagnosisMustExist` `[Tier=Tier3, Area=Service]`
- [ ] `Service_PrepaidContractRevenueDeferral_MustExist` `[Tier=Tier3, Area=Service]`
- [ ] `Service_ChangeContractCustomer_WorkflowMustExist` `[Tier=Tier3, Area=Service]`
- [ ] `Tax_TurnoverTax_CalculationMustExist` `[Tier=Tier3, Area=Tax]`
- [ ] `Tax_ChangeVatDate_WorkflowMustExist` `[Tier=Tier3, Area=Tax]`
- [ ] `Tax_DetectAffectedPeriods_OnFilingMustExist` `[Tier=Tier3, Area=Tax]`
- [ ] `Tax_BuildVatListing_ReportMustExist` `[Tier=Tier3, Area=Tax]`

## 前端 AI 框架对标契约 (33 红 + 1 绿基线)
文件：`tests/Ledgerline.Tests/FrontendAiFrameworkParityContractTests.cs`（共 34 条）

- [ ] `Existing_GatewayFiveToolAndTwoPhaseConfirm_ShouldRemainPresent` `[Tier=Existing, Area=Baseline]`
- [ ] `Tier1_Streaming_ShouldExposeSseOrAgUiStreamingChatEndpoint` `[Tier=Tier1, Area=Streaming]`
- [ ] `Tier1_Streaming_DrawerShouldStreamIncrementalTokensInsteadOfBlockingPost` `[Tier=Tier1, Area=Streaming]`
- [ ] `Tier1_Streaming_ShouldEmitTypedToolProgressAndLifecycleEvents` `[Tier=Tier1, Area=Streaming]`
- [ ] `Tier1_Streaming_DrawerShouldSupportAbortCancelActiveRun` `[Tier=Tier1, Area=Streaming]`
- [ ] `Tier1_ContextAwareness_ChatRequestShouldAcceptPageRouteAndActiveEntityContext` `[Tier=Tier1, Area=ContextAwareness]`
- [ ] `Tier1_ContextAwareness_DrawerShouldPassCurrentRouteAndEntityContextToGateway` `[Tier=Tier1, Area=ContextAwareness]`
- [ ] `Tier1_ContextAwareness_ShouldIncludeSelectedRowsFiltersAndActivePeriodInContext` `[Tier=Tier1, Area=ContextAwareness]`
- [ ] `Tier1_HitlApproval_ShouldSupportRejectAndSendDecisionBackToAgent` `[Tier=Tier1, Area=HitlApproval]`
- [ ] `Tier1_HitlApproval_ShouldSupportInlinePayloadEditingBeforeApproval` `[Tier=Tier1, Area=HitlApproval]`
- [ ] `Tier1_HitlApproval_ShouldRenderStructuredAccountingPreviewCardInsteadOfRawJson` `[Tier=Tier1, Area=HitlApproval]`
- [ ] `Tier1_AuditSecurity_ShouldPersistAiToolCallAuditLogTable` `[Tier=Tier1, Area=AuditSecurity]`
- [ ] `Tier1_AuditSecurity_ShouldRecordTokenLatencyAndCostTelemetry` `[Tier=Tier1, Area=AuditSecurity]`
- [ ] `Tier1_AuditSecurity_DrawerShouldExposeReadOnlyAuditModeToggle` `[Tier=Tier1, Area=AuditSecurity]`
- [ ] `Tier1_AuditSecurity_ShouldEnforceInputAndOutputGuardrails` `[Tier=Tier1, Area=AuditSecurity]`
- [ ] `Tier1_SessionHistory_ShouldPersistChatThreadsAndMessagesInDatabase` `[Tier=Tier1, Area=SessionHistory]`
- [ ] `Tier1_SessionHistory_DrawerShouldSupportMultiSessionSwitchRenameSearchDelete` `[Tier=Tier1, Area=SessionHistory]`
- [ ] `Tier1_Multimodal_DrawerShouldSupportFileUploadInChat` `[Tier=Tier1, Area=Multimodal]`
- [ ] `Tier1_Multimodal_GatewayShouldAcceptAttachmentsForDocumentExtraction` `[Tier=Tier1, Area=Multimodal]`
- [ ] `Tier2_GenerativeUi_ShouldRenderInteractiveDataTableCardsInsideChat` `[Tier=Tier2, Area=GenerativeUi]`
- [ ] `Tier2_GenerativeUi_ShouldRenderEntityDeepLinkCardsForVouchersAndDocuments` `[Tier=Tier2, Area=GenerativeUi]`
- [ ] `Tier2_GenerativeUi_ShouldRenderKpiAndReconciliationSummaryCards` `[Tier=Tier2, Area=GenerativeUi]`
- [ ] `Tier2_GenerativeUi_ShouldRenderInlineChartsForFinancialQueries` `[Tier=Tier2, Area=GenerativeUi]`
- [ ] `Tier2_GenerativeUi_ShouldRenderClickableSourceCitationsAndChips` `[Tier=Tier2, Area=GenerativeUi]`
- [ ] `Tier2_FrontendActions_ShouldSupportAgentTriggeredNavigation` `[Tier=Tier2, Area=FrontendActions]`
- [ ] `Tier2_FrontendActions_ShouldSupportPreFillingDraftFormsAndApplyingFilters` `[Tier=Tier2, Area=FrontendActions]`
- [ ] `Tier2_Streaming_DrawerShouldSupportRetryRegenerateLastResponse` `[Tier=Tier2, Area=Streaming]`
- [ ] `Tier2_UxRendering_DrawerShouldRenderMarkdownUsingMarkdig` `[Tier=Tier2, Area=UxRendering]`
- [ ] `Tier2_UxRendering_DrawerShouldProvideCopyMessageAndCodeBlockActions` `[Tier=Tier2, Area=UxRendering]`
- [ ] `Tier3_ConversationUx_ShouldSupportEditMessageAndForkBranch` `[Tier=Tier3, Area=ConversationUx]`
- [ ] `Tier3_ConversationUx_ShouldSupportThumbsUpDownFeedbackPersistence` `[Tier=Tier3, Area=ConversationUx]`
- [ ] `Tier3_ConversationUx_ShouldSupportEntityAtMentionAutocomplete` `[Tier=Tier3, Area=ConversationUx]`
- [ ] `Tier3_ConversationUx_ShouldSupportSlashCommandMenu` `[Tier=Tier3, Area=ConversationUx]`
- [ ] `Tier3_ConversationUx_ShouldSupportVoiceInputOrDictation` `[Tier=Tier3, Area=ConversationUx]`
