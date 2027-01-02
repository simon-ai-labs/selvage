# Tests per diagnostic

For every diagnostic in [diagnostics.md](diagnostics.md): the test that produces it, the test that shows a
neighbouring case without it, and the position that is asserted. `DiagnosticInventoryTests` compares this
table with the codes in the source, the build targets and `diagnostics.md`, and checks that every test
named here exists. It also checks that every code has its section in `diagnostics.md` and that the links of the analyzer lead
to these anchors; `DocumentationLinkTests` does the same for the links between the documents. That GitHub shows the page at
the anchor is not tested. That the tests pass is shown by a run, not by this table.

*Method* means the name of the marked method, *line* the source line of the `return` or clause, *call* the name of the called method at the call, *run* a
message without a source position because it concerns the whole run, *result* an assertion on the
structured result, where the build places the message at the method.

| Code | Produced by | Neighbour without it | Position |
|---|---|---|---|
| SEL1001 | `BinderDiagnosticTests.UnsupportedUnaryOperatorsAreReportedAtTheOperator` | `BinderDiagnosticTests.NegationKeepsItsOverflowModeAndWidth` | operator |
| SEL1002 | `ClauseNameTests.MemberInAClauseIsReportedOnceAtTheExpression` | `ClauseNameTests.ConstantIsItsValueWhereverItIsDeclared` | call |
| SEL1003 | `ReleaseDecisionTests.AutomatedRuleWithoutExamplesNeedsAnInputInsideThePrecondition` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL1004 | `ClauseNameTests.MemberInAClauseIsReportedOnceAtTheExpression` | `ClauseNameTests.ConstantIsItsValueWhereverItIsDeclared` | field |
| SEL1005 | `VerifyLoweringTests.TransitionWithoutStepAndMethodWithoutPostconditionAreReportedAtTheName` | `VerifyLoweringTests.VerifyMethodIsDeclaredAndBoundAtItsName` | method |
| SEL1006 | `ClausePlacementTests.PostconditionAboutAnotherTypeThanTheReturnTypeIsReported` | `ClausePlacementTests.PostconditionAboutTheReturnTypeIsBound` | clause |
| SEL1007 | `BinderDiagnosticTests.RuleIdDiagnosticsPointAtTheArgument` | `BinderTests.BindsRuleWithExactOverloadAndSignature` | argument |
| SEL1008 | `BinderDiagnosticTests.DuplicateRuleIdsAreReportedAtBothRules` | `BinderTests.BindsInvoicePilotRules` | both rules |
| SEL1009 | `VerifyLoweringTests.MethodsOutsideTheProfileAreReportedAtTheirName` | `VerifyLoweringTests.OneAndFiveParametersAndInternalMethodsAreInsideTheProfile` | method |
| SEL1010 | `BinderDiagnosticTests.UserDefinedOperatorsAreReportedWithTheirMetadataName` | `BinderTests.KeepsShortCircuitConversionAndConditional` | operator |
| SEL1011 | `ClauseNameTests.DynamicArgumentIsReportedAtTheArgument` | `BinderTests.KeepsShortCircuitConversionAndConditional` | argument |
| SEL1012 | `ClausePlacementTests.ClauseOutsideTheContractBlockIsReportedAtItsPosition` | `ClausePlacementTests.ClausesAtTheStartOfTheBodyAreBoundAlsoAroundConstants` | line and clause |
| SEL1013 | `ClausePlacementTests.ClauseWithoutVerifyIsReportedInEveryKindOfMember` | `ClausePlacementTests.MethodsOfAnotherSpecClassAreNotClauses` | line and clause |
| SEL1014 | `WorkflowStateTests.InitialStateOutsideSpecStateIsReportedAtTheCondition` | `WorkflowStateTests.WorkflowThatStaysInsideItsStatesIsAccepted` | condition |
| SEL1015 | `WorkflowStateTests.StepIntoAStateOutsideSpecStateIsReportedAtTheStep` | `WorkflowStateTests.WorkflowThatStaysInsideItsStatesIsAccepted` | step |
| SEL1016 | `ExceptionClauseTests.WhatTheClauseCannotSayIsReportedAtItsPlace` | `ExceptionClauseTests.RuleOnValuesKeepsItsInputsAndNamesTheExceptionsInOrder` | type argument |
| SEL1017 | `ContractChainTests.ChainNextToAMarkedMethodIsReportedAtEveryPlace` | `ContractChainTests.ContractProjectOfItsOwnIsBoundWithoutADiagnostic` | `Verify.For` |
| SEL1018 | `ClassRuleTests.WhatWouldBreakItIsReportedAtItsPlace` | `ClassRuleTests.AcceptedForms` | clause or field |
| SEL1101 | `VerifyTests.CorrectMethodOutsideTheCilModelIsUnsupportedAndNeverProven` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | method |
| SEL1102 | `BuildTests.FrameworkWithoutEvidenceIsStated` | `BuildTests.ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild` | run |
| SEL1103 | `ProofIndexTests.InvalidIndexWarnsAndIsReplaced` | `ProofIndexTests.RowsBindEveryHeaderFieldAndSurviveIndependentWrites` | run |
| SEL1104 | `ProofIndexTests.FailedWriteWarnsAndCancellationPropagates` | `ProofIndexTests.InvalidIndexWarnsAndIsReplaced` | run |
| SEL1105 | `LiveTests.AChangedEntryCostsAProofAndNothingElse` | `LiveTests.AChangedEntryCostsAProofAndNothingElse` | run |
| SEL2000 | `BuildTests.ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild` | `BuildTests.ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild` | run |
| SEL2001 | `VerifyTests.BrokenVariantIsRefutedWithNamedInputsAtTheReturnStatement` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | line |
| SEL2002 | `ReleaseDecisionTests.CatalogExampleCounterexampleNamesTheExpectedValue` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL2003 | `CallPreconditionTests.BookMustEnterRemainingInsideItsDomain` | `CallPreconditionTests.BookMustEnterRemainingInsideItsDomain` | call |
| SEL3000 | `BuildTests.CheckedArithmeticOfTheBuildAppliesToTheContract` | `BuildTests.CheckedArithmeticOfTheBuildAppliesToTheContract` | run |
| SEL3001 | `VerifyTests.MethodOutsideTheAutomationWithoutACounterexampleStaysOpen` | `VerifyTests.WrongMethodOutsideTheAutomationIsRefutedAndCheckAgrees` | method |
| SEL3002 | `EvaluatorTests.ResourceLimitIsUnknown` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL3003 | `CallPreconditionTests.WithoutAConfirmedCounterexampleTheCallStaysOpen` | `CallPreconditionTests.BookMustEnterRemainingInsideItsDomain` | call |
| SEL3004 | `EvaluatorTests.WhatStartsFromTheRuleOfAClassHoldsOnlyIfAllKeepIt` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL4000 | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | run |
| SEL4001 | `VerifyTests.MissingProverIsReportedAsMissingComponent` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SEL4002 | `CheckTests.EverySuppliedAssemblyMustExistAndBelongToTheRules` | `CheckTests.EverySuppliedAssemblyMustExistAndBelongToTheRules` | run |
| SEL4003 | `ReleaseTests.ApprovedRequiredSetRejectsALaterRunWithoutOneOfItsRules` | `ReleaseTests.ApprovedRequiredSetRejectsALaterRunWithoutOneOfItsRules` | run |
| SEL4004 | `ReleaseTests.ApprovalBindsTheContractButNotTheImplementation` | `ReleaseTests.ApprovalBindsTheContractButNotTheImplementation` | run |
| SEL4005 | `CatalogModeTests.ContractForAnotherMethodThanTheCatalogNamesIsRejected` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SEL4006 | `CommandLineTests.InspectReportsEveryResolutionFailureWithItsCode` | `CommandLineTests.InspectListsIdentityReferencesAndStaticMethods` | run |
| SEL4007 | `CheckTests.ReportOfAProofOfAnotherStatementIsRejected` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SEL4008 | `CheckTests.AxiomOutsideTheLockIsRejected` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SEL4009 | `CheckTests.LockWithAnotherSdkRejectsVerifyAndCheckAlike` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SEL4010 | `VerifyTests.ToolThatIsNotTheProverIsATechnicalError` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SEL4011 | `VerifyTests.ApplicationProofFileInTheProofPackageBlocksEveryResult` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SEL4012 | `CheckTests.ReportOfTheOtherMethodOfTheSameAssemblyIsRejected` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SEL4013 | `EvaluatorTests.RequiredLevelAboveProvenLevelIsRejected` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL4014 | `EvaluatorTests.ExampleConflictIsAnError` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL4015 | `ContractCommandTests.EmitLeanRejectsARuleTheProjectDoesNotContain` | `ContractCommandTests.BindListsEveryRuleWithDigestAndSignatureAndWritesTheContract` | run |
| SEL4016 | `EvaluatorTests.WrongProfileIsRejected` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL4017 | `CheckTests.AlteredRawReportIsRejectedAsTampered` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SEL4018 | `CheckTests.WithoutEvidenceEveryRequiredRuleIsMissing` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SEL4019 | `ApprovalAndInputsTests.ApprovalWithoutRulesIsRejected` | `ApprovalAndInputsTests.ApprovalIsReadOnlyInItsSchemaForItsProfileAndWithEveryContract` | run |
| SEL4020 | `BuildTests.BuildWithoutVerificationFailsInEveryConfiguration` | `BuildTests.BuildWithoutVerificationFailsInEveryConfiguration` | run |
| SEL4021 | `BuildTests.PackageRefusesABuildInWhichNothingCanBeProven` | `BuildTests.PackageRefusesABuildInWhichNothingCanBeProven` | run |
| SEL4022 | `CommandLineTests.EmptyPathIsAUsageErrorThatNamesTheOption` | `CommandLineTests.PathThatNamesNothingKeepsItsDiagnostic` | run |
| SEL4023 | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | run |
| SEL4024 | `BuildTests.DeliveryWithoutABuildNeedsTheProofOfItsBytes` | `BuildTests.DeliveryWithoutABuildNeedsTheProofOfItsBytes` | run |
| SEL4025 | `VerifyTests.DllWithNativeCodeIsNotVerified` | `VerifyTests.DllWithNativeCodeIsNotVerified` | method |
| SEL4026 | `EvaluatorTests.DivergenceOfTheRuntimeIsAnError` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SEL4027 | `OriginTests.DllThatIsHandedOverIsRefusedIfAnotherFileWasCompiled` | `OriginTests.DllOfAnotherCommitIsProven` | run |
| SEL4028 | `ReuseTests.SecondKernelIsAskedOnlyOnRequestAndDemandedByTheDecision` | `ReuseTests.SecondKernelIsAskedOnlyOnRequestAndDemandedByTheDecision` | result |
| SEL4029 | `ProofLibraryTests.AnotherLibraryStopsEveryCommandThatRestsOnIt` | `ProofLibraryTests.LineEndingsAndFurtherFilesMakeNoOtherLibrary` | run |
| SEL4030 | `EveryBuildTests.CodeThatNeedsDebugStopsTheBuildAndIsNotProvenLater` | `EveryBuildTests.SymbolsAreThoseOfARelease` | run |
| SEL4031 | `EveryBuildTests.WarningBuildKeepsTheRefutationAndDeliveryChecksTheBytes` | `BuildPolicyTests.NearestFileReplacesAllSettings` | run |
| SEL4032 | `LiveTests.TheServiceIsStartedAskedAndStoppedByHand` | `LiveTests.TheServiceIsStartedAskedAndStoppedByHand` | run |
| SEL4033 | `BuildTests.ReleaseIsRefusedIfADefinitionBehindTheStatementIsAnotherOne` | `ToolTests.ProofOfAnotherStatementIsFoundByItsDefinitions` | result |
| SEL4034 | `BuildTests.DemandedApprovalStopsTheBuildAtTheMethod` | `ReleaseTests.DemandedApprovalStopsVerifyAcceptAndCheckAtEveryRuleNobodyApproved` | method |
| SEL4035 | `StopTests.AStoppedCommandStartsNothingAndLeavesNoReceipt` | `StopTests.ACancellationThatNobodyAskedForPassesUnchanged` | run |
| SEL5001 | `HintTests.UnreachedBranchIsNamedAtItsLineAndOnlyThere` | `HintTests.UnreachedBranchIsNamedAtItsLineAndOnlyThere` | line |
| SEL5002 | `HintTests.UnreachedBranchIsNamedAtItsLineAndOnlyThere` | `HintsTests.MessageNamesThePlaceAndTheReason` | line |
| SEL5003 | `ThreadTests.EachRuleSaysWhetherItNeedsThatNoOtherThreadWrites` | `ThreadReadsTests.EachFieldReadOnceNeedsNoAssumption` | line |

A test that stands in both columns contains both cases.

## Not produced by a test

Only what an elapsed time budget triggers, because no test runs into one (AGENTS.md, section 7): `SEL3001`
for a used-up budget of Lean, `SEL4010` for a used-up budget of the probe process, and the stopping of the
process itself. How a recorded timeout is evaluated is tested (`EvaluatorTests.PipelineTimeoutIsUnknown`,
`EvidenceDetailTests.ProofWithoutAnEndNamesTheClausesThatWereNotDecidedEither`). For the same reason no test shows that the questions about an open rule stop
when their time is used up, that the clauses are asked on their own after a proof that reached its limit, that a run says every 30 seconds which rules are at work, and that the search for `SEL5001` ends when its time is used up, with the line that says so;
what is left of the time and the text of that line are tested with given values. Nor does one show that Selvage waits at most 5 seconds for the output once a tool has ended, which matters only if the tool left a process
behind that holds the output open.

`SEL2002`, `SEL3002`, `SEL4013`, `SEL4014`, `SEL4016` and `SEL4026` are produced from prepared evidence in component
tests, not by a run of the real prover. For `SEL3002`, `ToolTests.LimitsOfLeanAreToldFromAFailure` runs the real Lean into each of its limits and checks how they are read, and `OracleTests.RuleThatNeedsTooMuchMemoryIsOpenAndHidesNoCounterexample` shows the whole run. `SEL4016` is also produced by a build: `BuildTests.ReleaseBuildWithoutOptimizeStops`.

`SEL4035` is produced by a cancelled token in the place of the signal. That a signal cancels it, and that the system ends the tools when `selvage` is gone, only a process shows that gets one; this was tried by hand ([status.md](status.md#never-run-so-far)).

`SEL4010` also stands for every file and directory of a run that cannot be used. `CommandLineTests.AnOutputBelowAFileIsNamed` and `McpTests.ConfigureNamesAFileThatCannotBeUsed` produce it, `UnusablePathTests` with the commands that build a project, and
`ArchitectureTests.AFileThatCannotBeUsedEndsTheCommand` shows that no step goes on without the file. `EvidenceStoreTests.EvidenceThatCannotBeOpenedIsAProblemOfItsRule` produces `SEL4007` for evidence that is there and cannot be read.

`SEL4022` stands for every argument that cannot be used. `CommandLineTests.TimeoutOutsideItsBoundsIsAUsageError` produces it for a value
outside its range, and `CommandLineTests.OnlyAnUnusableArgumentIsAUsageError` shows that an exception from inside a command does not end in it.
