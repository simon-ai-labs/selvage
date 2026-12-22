# Tests per diagnostic

For every diagnostic in [diagnostics.md](diagnostics.md): the test that produces it, the test that shows a
neighbouring case without it, and the position that is asserted. `DiagnosticInventoryTests` compares this
table with the codes in the source, the build targets and `diagnostics.md`, and checks that every test
named here exists. That the tests pass is shown by a run, not by this table.

*Method* means the name of the marked method, *line* the source line of the `return` or clause, *run* a
message without a source position because it concerns the whole run, *result* an assertion on the
structured result, where the build places the message at the method.

| Code | Produced by | Neighbour without it | Position |
|---|---|---|---|
| SIZ1001 | `BinderDiagnosticTests.UnsupportedUnaryOperatorsAreReportedAtTheOperator` | `BinderDiagnosticTests.NegationKeepsItsOverflowModeAndWidth` | operator |
| SIZ1002 | `AnalyzerTests.MethodCallInContractIsReportedInTheEditor` | `AnalyzerTests.ValidRuleProducesNoDiagnostic` | call |
| SIZ1003 | `ReleaseDecisionTests.AutomatedRuleWithoutExamplesNeedsAnInputInsideThePrecondition` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SIZ1004 | `BinderDiagnosticTests.ConstantLocalIsInlinedAndMutableLocalIsACapture` | `BinderDiagnosticTests.ConstantLocalIsInlinedAndMutableLocalIsACapture` | variable |
| SIZ1005 | `VerifyLoweringTests.TransitionWithoutStepAndMethodWithoutPostconditionAreReportedAtTheName` | `VerifyLoweringTests.VerifyMethodIsDeclaredAndBoundAtItsName` | method |
| SIZ1006 | `ClausePlacementTests.PostconditionAboutAnotherTypeThanTheReturnTypeIsReported` | `ClausePlacementTests.PostconditionAboutTheReturnTypeIsBound` | clause |
| SIZ1007 | `BinderDiagnosticTests.RuleIdDiagnosticsPointAtTheArgument` | `BinderTests.BindsRuleWithExactOverloadAndSignature` | argument |
| SIZ1008 | `BinderDiagnosticTests.DuplicateRuleIdsAreReportedAtBothRules` | `BinderTests.BindsInvoicePilotRules` | both rules |
| SIZ1009 | `VerifyLoweringTests.MethodsOutsideTheProfileAreReportedAtTheirName` | `VerifyLoweringTests.OneAndFiveParametersAndInternalMethodsAreInsideTheProfile` | method |
| SIZ1010 | `BinderDiagnosticTests.UserDefinedOperatorsAreReportedWithTheirMetadataName` | `BinderTests.KeepsShortCircuitConversionAndConditional` | operator |
| SIZ1011 | `BinderTests.RejectsDynamic` | `BinderTests.KeepsShortCircuitConversionAndConditional` | code only |
| SIZ1012 | `ClausePlacementTests.ClauseOutsideTheContractBlockIsReportedAtItsPosition` | `ClausePlacementTests.ClausesAtTheStartOfTheBodyAreBoundAlsoAroundConstants` | line and clause |
| SIZ1013 | `ClausePlacementTests.ClauseWithoutVerifyIsReportedInEveryKindOfMember` | `ClausePlacementTests.MethodsOfAnotherSpecClassAreNotClauses` | line and clause |
| SIZ1101 | `VerifyTests.CorrectMethodOutsideTheCilModelIsUnsupportedAndNeverProven` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | method |
| SIZ1102 | `BuildTests.FrameworkWithoutEvidenceIsStated` | `BuildTests.ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild` | run |
| SIZ2000 | `BuildTests.ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild` | `BuildTests.ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild` | run |
| SIZ2001 | `VerifyTests.BrokenVariantIsRefutedWithNamedInputsAtTheReturnStatement` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | line |
| SIZ2002 | `ReleaseDecisionTests.CatalogExampleCounterexampleNamesTheExpectedValue` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SIZ3000 | `BuildTests.CheckedArithmeticOfTheBuildAppliesToTheContract` | `BuildTests.CheckedArithmeticOfTheBuildAppliesToTheContract` | run |
| SIZ3001 | `VerifyTests.MethodOutsideTheAutomationStaysOpen` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | method |
| SIZ3002 | `EvaluatorTests.ResourceLimitIsUnknown` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SIZ4000 | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | run |
| SIZ4001 | `VerifyTests.MissingProverIsReportedAsMissingComponent` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SIZ4002 | `CheckTests.EverySuppliedAssemblyMustExistAndBelongToTheRules` | `CheckTests.EverySuppliedAssemblyMustExistAndBelongToTheRules` | run |
| SIZ4003 | `ReleaseTests.ApprovedRequiredSetRejectsALaterRunWithoutOneOfItsRules` | `ReleaseTests.ApprovedRequiredSetRejectsALaterRunWithoutOneOfItsRules` | run |
| SIZ4004 | `ReleaseTests.ApprovalBindsTheContractButNotTheImplementation` | `ReleaseTests.ApprovalBindsTheContractButNotTheImplementation` | run |
| SIZ4005 | `CatalogModeTests.ContractForAnotherMethodThanTheCatalogNamesIsRejected` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SIZ4006 | `CommandLineTests.InspectReportsEveryResolutionFailureWithItsCode` | `CommandLineTests.InspectListsIdentityReferencesAndStaticMethods` | run |
| SIZ4007 | `CheckTests.ReportOfAProofOfAnotherStatementIsRejected` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SIZ4008 | `CheckTests.AxiomOutsideTheLockIsRejected` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SIZ4009 | `CheckTests.LockWithAnotherSdkRejectsVerifyAndCheckAlike` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SIZ4010 | `VerifyTests.ToolThatIsNotTheProverIsATechnicalError` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SIZ4011 | `VerifyTests.ApplicationProofFileInTheProofPackageBlocksEveryResult` | `VerifyTests.SampleWithCorrectMethodsIsProvenAndReleased` | result |
| SIZ4012 | `CheckTests.ReportOfTheOtherMethodOfTheSameAssemblyIsRejected` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SIZ4013 | `EvaluatorTests.RequiredLevelAboveProvenLevelIsRejected` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SIZ4014 | `EvaluatorTests.ExampleConflictIsAnError` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SIZ4015 | `ContractCommandTests.EmitLeanRejectsARuleTheProjectDoesNotContain` | `ContractCommandTests.BindListsEveryRuleWithDigestAndSignatureAndWritesTheContract` | run |
| SIZ4016 | `EvaluatorTests.WrongProfileIsRejected` | `EvaluatorTests.ValidEvidenceIsProven` | result |
| SIZ4017 | `CheckTests.AlteredRawReportIsRejectedAsTampered` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SIZ4018 | `CheckTests.WithoutEvidenceEveryRequiredRuleIsMissing` | `CheckTests.ExistingEvidenceIsAcceptedWithoutANewProof` | result |
| SIZ4019 | `ApprovalAndInputsTests.ApprovalWithoutRulesIsRejected` | `ApprovalAndInputsTests.ApprovalIsReadOnlyInItsSchemaForItsProfileAndWithEveryContract` | run |
| SIZ4020 | `BuildTests.ReleaseBuildWithoutVerificationFailsAndDebugStaysFree` | `BuildTests.ReleaseBuildWithoutVerificationFailsAndDebugStaysFree` | run |
| SIZ4021 | `BuildTests.PackageRefusesAReleaseBuildInWhichNothingCanBeProven` | `BuildTests.PackageRefusesAReleaseBuildInWhichNothingCanBeProven` | run |
| SIZ4022 | `CommandLineTests.TimeoutOutsideItsBoundsIsAUsageError` | `CommandLineTests.TimeoutAtItsBoundsIsRead` | run |
| SIZ4023 | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | `BuildTests.OnlyAFreshProofOfThisBuildCounts` | run |

A test that stands in both columns contains both cases.

## Not produced by a test

Only what an elapsed time budget triggers, because no test runs into one (AGENTS.md, section 7): `SIZ3001`
for a used-up budget of Lean, `SIZ4010` for a used-up budget of the probe process, and the stopping of the
process itself. How a recorded timeout is evaluated is tested (`EvaluatorTests.PipelineTimeoutIsUnknown`).

`SIZ1011` is asserted by its code; its position is the compiler's and not asserted. `SIZ2002`, `SIZ3002`,
`SIZ4013`, `SIZ4014` and `SIZ4016` are produced from prepared evidence in component tests, not by a run of
the real prover.
