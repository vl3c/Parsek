"""Unit tests for rendercompose.py, the pure M-A7 render-composition verifier.

Runnable with the stdlib runner only (NO pytest, NO KSP, NO network)::

    python -m unittest discover -s harness/lib

Corpus: PRODUCTION-SHAPED synthetic ``RENDER_MANIFEST`` text as module-level
string literals, authored against the SPEC schema (``.scout/SPEC.md`` "Manifest
schema (ConfigNode text, version 1)") the C# ``RenderCompositionManifest`` writer
implements. One rich positive fixture (two units, two cycles each, holds, a
loiter cut, a descent, seams, a route section) plus one violating fixture per
defect class, plus the adversarial mutations a torn or hand-edited file
produces.

The CONSTANTS block of the well-formed fixtures is RENDERED FROM
``rendercompose.RATIFIED_TOLERANCES`` rather than copied into the literal, on
purpose: a second hand-maintained copy of a moving table is a second thing to
leave stale, and RC-CONST's drift path is exercised by a dedicated fixture that
DOES carry literal values. The table itself is pinned exactly by
``RatifiedTableTests``.

The binding properties throughout, mirroring test_saveparse.py's:

- a manifest that cannot be parsed must NEVER read as "zero records";
- a clause the manifest cannot answer must land in the defined-unevaluable
  ledger, never silently pass and never falsely red;
- every finding cites a contract.

One test is deliberately SKIPPED: the byte-copied C# writer fixture the SPEC
asks for cannot exist until Phase 1 lands its sample output. It names the file
it will read so the reconciliation step is a wiring change, not a rediscovery.
"""

import math
import unittest

import rendercompose as rc
import saveparse


# ---------------------------------------------------------------------------
# Fixture construction helpers.
# ---------------------------------------------------------------------------

CONSTANTS_TOKEN = "%CONSTANTS%"


def render_constants(indent="\t\t", overrides=None, drop=()):
    """The CONSTANTS body, rendered from the ratified table.

    ``overrides`` re-spells one key's value (the RC-CONST drift fixture);
    ``drop`` omits keys entirely (the missing-constant path)."""
    overrides = overrides or {}
    lines = []
    for name in sorted(rc.RATIFIED_TOLERANCES):
        if name in drop:
            continue
        value = overrides.get(name, rc.RATIFIED_TOLERANCES[name])
        lines.append("%s%s = %r" % (indent, name, value))
    return "\n".join(lines)


def build(text, **kwargs):
    """Fill the CONSTANTS placeholder and parse."""
    return rc.parse_render_manifest(fill(text, **kwargs))


def fill(text, **kwargs):
    return text.replace(CONSTANTS_TOKEN, render_constants(**kwargs))


# ---------------------------------------------------------------------------
# The rich positive fixture.
#
# Unit A (Flight, owner 0): a re-aimed two-member loop with one loiter cut, an
# arrival hold, a joint (D8) secondary and a descent member. Two observed cycles
# bounded by three cycle-rollover events, fully covered by four dwells.
# Unit B (TrackingStation, owner 1): a route-backed two-member loop, two cycles,
# no cuts and no hold.
#
# The arithmetic is hand-derived so every recomputation agrees:
#   compressed span A = (2000 - 1000) - 300 = 700
#   W_0 = 100, cadence % alignPeriod = 4000 % 500 = 0  =>  W_N = 100 for all N
#   entry_offset0 = 10000 + (compress(1800) - 1000) - 1800 = 8700
#   descent cycle 0: entry = 10000 + 0*4000 + (compress(1700) - 1000) = 10400,
#                    trigger = 10400 + ((1700 - 10400) mod 3000) = 10700
#   descent cycle 1: entry = 14400, trigger = 16700; residual 0 deg both cycles.
# ---------------------------------------------------------------------------

POSITIVE_MANIFEST = """\
RENDER_MANIFEST
{
	schemaVersion = 1
	exportUT = 24000.0
	exportReason = verb
	scene = FLIGHT
	saveName = m-a7-reading
	envArmed = True
	forceArmed = False
	mapRenderTracingOn = True
	CONSTANTS
	{
%CONSTANTS%
	}
	PLAN
	{
		UNIT
		{
			host = Flight
			planSeq = 0
			signatureHash = 8811223344
			ownerIndex = 0
			spanStartUT = 1000.0
			spanEndUT = 2000.0
			cadenceSeconds = 4000.0
			overlapCadenceSeconds = 4000.0
			phaseAnchorUT = 10000.0
			isReaim = True
			hasRelaunchSchedule = True
			MEMBER
			{
				index = 0
				recId = recA0
				startUT = 1000.0
				endUT = 1600.0
			}
			MEMBER
			{
				index = 1
				recId = recA1
				startUT = 1600.0
				endUT = 2000.0
			}
			LOITER_CUT
			{
				startUT = 1200.0
				lengthSeconds = 300.0
			}
			arrivalHoldSeconds = 100.0
			arrivalHoldAtUT = 1800.0
			arrivalAlignPeriodSeconds = 500.0
			arrivalJointSecondaryPeriodSeconds = 500.0
			arrivalJointSecondaryToleranceSeconds = 1.0
			arrivalJointMaxWholeHoldPeriods = 64
			launchBodyRotationPeriodSeconds = 21549.425183089825
			launchHoldEngaged = True
			recordedSoiExitUT = 1450.0
			descentMemberIndices = 1
			recordedDeorbitUT = 1700.0
			descentEndUT = 1950.0
			destinationBodyRotationPeriodSeconds = 3000.0
			loiterPeriodSeconds = 150.0
			captureShiftSeconds = 0.0
			parkingConicEndUT = 1700.0
			transferMemberIndex = 0
			firstDeorbitLegStartUT = 1700.0
			transferMemberRecordingId = recA0
			REAIM_SCHEDULE
			{
				firstDepartureUT = 10000.0
				synodicPeriodSeconds = 4000.0
				tofSeconds = 600.0
				phaseAnchorUT = 10000.0
				cadenceSeconds = 4000.0
				prograde = True
			}
		}
		UNIT
		{
			host = TrackingStation
			planSeq = 1
			signatureHash = 9911223344
			ownerIndex = 1
			spanStartUT = 500.0
			spanEndUT = 900.0
			cadenceSeconds = 2000.0
			overlapCadenceSeconds = 2000.0
			phaseAnchorUT = 20000.0
			isReaim = False
			hasRelaunchSchedule = False
			MEMBER
			{
				index = 2
				recId = recB0
				startUT = 500.0
				endUT = 700.0
			}
			MEMBER
			{
				index = 3
				recId = recB1
				startUT = 700.0
				endUT = 900.0
			}
			arrivalHoldSeconds = 0.0
			ROUTE
			{
				routeId = route-1
				backingMissionTreeId = tree-77
				recordedDockUT = 800.0
				recordedOriginUndockUT = 520.0
				dispatchWindowPeriod = 0.0
				excludedIntervalKeys = k1;k2
			}
		}
	}
	CHAIN
	{
		CHAIN_BUILD
		{
			pid = 5001
			recId = recA0
			committedIndex = 0
			ut = 10000.0
			signature = sigA
			windowIndex = 0
			provenance = spine
			hasReaimedSegments = True
			seamSource = assembler
			PHASE
			{
				kind = ascent
				provenance = recorded
				body = Kerbin
				startUT = 10000.0
				endUT = 12000.0
			}
			PHASE
			{
				kind = heliocentric-transfer
				provenance = synthesized
				body = Kerbin
				startUT = 12000.0
				endUT = 16000.0
			}
			PHASE
			{
				kind = descent
				provenance = recorded
				body = Mun
				startUT = 16000.0
				endUT = 18000.0
			}
			SEAM
			{
				boundaryIndex = 1
				kind = rigid
			}
			SEAM
			{
				boundaryIndex = 2
				kind = flexible-soi
			}
		}
		CHAIN_BUILD
		{
			pid = 5003
			recId = recB0
			committedIndex = 2
			ut = 20000.0
			signature = sigB
			windowIndex = 0
			provenance = assembler-fallback
			hasReaimedSegments = False
			seamSource = assembler
			PHASE
			{
				kind = soi-arrival
				provenance = recorded
				body = Kerbin
				startUT = 20000.0
				endUT = 22000.0
			}
			SEAM
			{
				boundaryIndex = 1
				kind = rigid
			}
		}
	}
	OBSERVED
	{
		DWELL
		{
			pid = 5001
			recId = recA0
			committedIndex = 0
			chainSignature = sigA
			segmentIndex = 0
			phaseKind = ascent
			treatment = TracedPath
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			ownerIndex = 0
			openUT = 10000.0
			closeUT = 12000.0
			openLoopUT = 1000.0
			closeLoopUT = 1600.0
			frames = 100
			warp1x = 80
			warpPhys = 0
			warp100 = 20
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 1000.0
			maxHeadUT = 1600.0
			maxUtStep = 5.0
			openBody = Kerbin
			openX = 100.0
			openY = 200.0
			openZ = 300.0
			closeBody = Kerbin
			closeX = 110.0
			closeY = 220.0
			closeZ = 330.0
			markerDecision = True
			markerTracedPath = True
			markerPolyline = True
			markerIconSuppressed = False
		}
		DWELL
		{
			pid = 5002
			recId = recA1
			committedIndex = 1
			chainSignature = sigA
			segmentIndex = 2
			phaseKind = descent
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Mun
			ownerIndex = 0
			openUT = 12000.0
			closeUT = 14000.0
			openLoopUT = 1600.0
			closeLoopUT = 2000.0
			frames = 90
			warp1x = 70
			warpPhys = 0
			warp100 = 20
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 1600.0
			maxHeadUT = 2000.0
			maxUtStep = 5.0
			markerDecision = True
			markerTracedPath = False
			markerPolyline = False
			markerIconSuppressed = False
		}
		DWELL
		{
			pid = 5001
			recId = recA0
			committedIndex = 0
			chainSignature = sigA
			segmentIndex = 0
			phaseKind = ascent
			treatment = TracedPath
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			ownerIndex = 0
			openUT = 14000.0
			closeUT = 16000.0
			openLoopUT = 1000.0
			closeLoopUT = 1600.0
			frames = 100
			warp1x = 80
			warpPhys = 0
			warp100 = 20
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 1000.0
			maxHeadUT = 1600.0
			maxUtStep = 5.0
			markerDecision = True
			markerTracedPath = True
			markerPolyline = True
			markerIconSuppressed = False
		}
		DWELL
		{
			pid = 5002
			recId = recA1
			committedIndex = 1
			chainSignature = sigA
			segmentIndex = 2
			phaseKind = descent
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Mun
			ownerIndex = 0
			openUT = 16000.0
			closeUT = 18000.0
			openLoopUT = 1600.0
			closeLoopUT = 2000.0
			frames = 90
			warp1x = 70
			warpPhys = 0
			warp100 = 20
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 1600.0
			maxHeadUT = 2000.0
			maxUtStep = 5.0
			markerDecision = True
			markerTracedPath = False
			markerPolyline = False
			markerIconSuppressed = False
		}
		DWELL
		{
			pid = 5003
			recId = recB0
			committedIndex = 2
			chainSignature = sigB
			segmentIndex = 0
			phaseKind = soi-arrival
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			ownerIndex = 1
			openUT = 20000.0
			closeUT = 21000.0
			openLoopUT = 500.0
			closeLoopUT = 700.0
			frames = 40
			warp1x = 40
			warpPhys = 0
			warp100 = 0
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 500.0
			maxHeadUT = 700.0
			maxUtStep = 8.0
			markerDecision = True
		}
		DWELL
		{
			pid = 5004
			recId = recB1
			committedIndex = 3
			chainSignature = sigB
			segmentIndex = 1
			phaseKind = surface
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			ownerIndex = 1
			openUT = 21000.0
			closeUT = 22000.0
			openLoopUT = 700.0
			closeLoopUT = 900.0
			frames = 40
			warp1x = 40
			warpPhys = 0
			warp100 = 0
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 700.0
			maxHeadUT = 900.0
			maxUtStep = 8.0
			markerDecision = True
		}
		DWELL
		{
			pid = 5003
			recId = recB0
			committedIndex = 2
			chainSignature = sigB
			segmentIndex = 0
			phaseKind = soi-arrival
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			ownerIndex = 1
			openUT = 22000.0
			closeUT = 23000.0
			openLoopUT = 500.0
			closeLoopUT = 700.0
			frames = 40
			warp1x = 40
			warpPhys = 0
			warp100 = 0
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 500.0
			maxHeadUT = 700.0
			maxUtStep = 8.0
			markerDecision = True
		}
		DWELL
		{
			pid = 5004
			recId = recB1
			committedIndex = 3
			chainSignature = sigB
			segmentIndex = 1
			phaseKind = surface
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			ownerIndex = 1
			openUT = 23000.0
			closeUT = 24000.0
			openLoopUT = 700.0
			closeLoopUT = 900.0
			frames = 40
			warp1x = 40
			warpPhys = 0
			warp100 = 0
			warp1000 = 0
			warpHigh = 0
			minHeadUT = 700.0
			maxHeadUT = 900.0
			maxUtStep = 8.0
			markerDecision = True
		}
		TRANSITION
		{
			pid = 5001
			ut = 12000.0
			fromPhaseKind = ascent
			toPhaseKind = heliocentric-transfer
			fromTreatment = TracedPath
			toTreatment = StockConic
			fromBody = Kerbin
			toBody = Kerbin
			fromSegmentIndex = 0
			toSegmentIndex = 1
			chainSignature = sigA
		}
		TRANSITION
		{
			pid = 5002
			ut = 16000.0
			fromPhaseKind = heliocentric-transfer
			toPhaseKind = descent
			fromTreatment = StockConic
			toTreatment = StockConic
			fromBody = Kerbin
			toBody = Mun
			fromSegmentIndex = 1
			toSegmentIndex = 2
			chainSignature = sigA
		}
		SEAM_TANGENT
		{
			pid = 5001
			recId = recA0
			legIndex = 3
			ut = 12000.0
			continuous = True
			angleRad = 0.05
			toleranceRadians = 0.1
		}
		SEAM_ENDPOINT
		{
			pid = 5002
			recId = recA1
			ut = 16000.0
			sampled = True
			ratio = 1.002
			endpointDistanceMeters = 2434105.0
			soiRadiusMeters = 2429559.1
			ratioTolerance = 1.005
			outsideSoi = True
			fromBody = Kerbin
			toBody = Mun
			recordedSeamUT = 1600.0
			seamUT = 16000.0
			clockConvention = rendered
			seedKind = recorded
		}
		CLOCK_EVENT
		{
			kind = cycle-rollover
			ownerIndex = 0
			cycleIndex = 0
			ut = 10000.0
		}
		CLOCK_EVENT
		{
			kind = cycle-rollover
			ownerIndex = 0
			cycleIndex = 1
			ut = 14000.0
		}
		CLOCK_EVENT
		{
			kind = cycle-rollover
			ownerIndex = 0
			cycleIndex = 2
			ut = 18000.0
		}
		CLOCK_EVENT
		{
			kind = descent-phase
			ownerIndex = 1
			cycleIndex = 0
			ut = 10700.0
			detailA = 10700.0
			detailB = 10400.0
			detailC = 0.0
			detailS = Descent
			detailD = 1700.0
		}
		CLOCK_EVENT
		{
			kind = descent-phase
			ownerIndex = 1
			cycleIndex = 1
			ut = 16700.0
			detailA = 16700.0
			detailB = 14400.0
			detailC = 0.0
			detailS = Descent
			detailD = 1700.0
		}
		CLOCK_EVENT
		{
			kind = hold-engage
			ownerIndex = 0
			cycleIndex = 0
			ut = 10500.0
			detailA = 0.0
			detailB = 1800.0
			detailC = 0.0
			detailS = 
		}
		CLOCK_EVENT
		{
			kind = hold-release
			ownerIndex = 0
			cycleIndex = 0
			ut = 10600.0
			detailA = 0.0
			detailB = 1800.0
			detailC = 100.0
			detailS = 
		}
		CLOCK_EVENT
		{
			kind = reaim-window
			ownerIndex = 0
			cycleIndex = 0
			ut = 10000.0
			detailA = 0.0
			detailB = 1600.0
			detailC = 0.0
			detailS = recA0
		}
		CLOCK_EVENT
		{
			kind = cycle-rollover
			ownerIndex = 1
			cycleIndex = 0
			ut = 20000.0
		}
		CLOCK_EVENT
		{
			kind = cycle-rollover
			ownerIndex = 1
			cycleIndex = 1
			ut = 22000.0
		}
		CLOCK_EVENT
		{
			kind = cycle-rollover
			ownerIndex = 1
			cycleIndex = 2
			ut = 24000.0
		}
		LINE_BRANCH
		{
			pid = 5001
			recId = recA0
			ut = 10000.0
			reason = visible-body-frame
			lineActive = True
			drawIcons = 0
			iconSuppressed = False
			coverage = Inside
		}
		OWNERSHIP_CHANGE
		{
			recId = recA0
			ut = 10000.0
			event = appear
		}
		OWNERSHIP_CHANGE
		{
			recId = recA0
			ut = 12000.0
			event = disappear
		}
		OWNERSHIP_CHANGE
		{
			recId = recA0
			ut = 14000.0
			event = appear
		}
		OWNERSHIP_CHANGE
		{
			recId = recA0
			ut = 16000.0
			event = disappear
		}
	}
}
"""


def variant(*pairs):
    """The positive fixture with one or more single-occurrence substitutions.

    Mutating the POSITIVE text (rather than authoring a second full manifest)
    keeps every violating fixture's delta visible in one line, which is what
    makes "this fixture reds for THIS reason" checkable by reading the test."""
    text = POSITIVE_MANIFEST
    for old, new in pairs:
        if text.count(old) != 1:
            raise AssertionError(
                "variant anchor %r occurs %d times in POSITIVE_MANIFEST - a "
                "fixture mutation must be unambiguous" % (old, text.count(old)))
        text = text.replace(old, new, 1)
    return text


# One extra dwell block, appended inside OBSERVED, used by the overlong-hold
# fixture. It sits AFTER unit A's last cycle window so it perturbs nothing else.
OVERLONG_INTERIOR_GAP_DWELL = """\
		DWELL
		{
			pid = 5001
			recId = recA0
			committedIndex = 0
			chainSignature = sigA
			segmentIndex = 1
			phaseKind = Hold
			treatment = StockConic
			visible = True
			coverage = InInteriorGap
			frameBody = Kerbin
			openUT = 18000.0
			closeUT = 23000.0
			frames = 500
			warp1x = 500
			warpPhys = 0
			warp100 = 0
			warp1000 = 0
			warpHigh = 0
			maxUtStep = 5.0
			markerDecision = True
		}
	}
}
"""

TRUNCATED_DWELL_RECORD = """\
		TRUNCATED
		{
			section = DWELL
			pid = 5001
			kind = dwell
			droppedCount = 17
		}
	}
}
"""

UNKNOWN_OBSERVED_RECORD = """\
		MYSTERY_RECORD
		{
			pid = 5001
			ut = 11000.0
		}
	}
}
"""

# The s15 deviation-#5 calibration shape B: a recording whose ONLY dwell is
# StockConic and still open at export, opening 1 s after its ownership publish
# closed. See `RuleBehaviourTests`' calibration block for what the real manifest
# showed. openUT sits after every other unit's cycle windows so it perturbs
# nothing else; closeUT is the fixture's exportUT, which is what the C# writer
# stamps on a dwell that was still open when the scene exited.
S15_LEAD_IN_OPEN_DWELL = """\
		DWELL
		{
			pid = 6100
			recId = recS15
			committedIndex = 9
			chainSignature = sigS15
			segmentIndex = 1
			phaseKind = DepartureLoiter
			treatment = StockConic
			visible = True
			coverage = InSegment
			frameBody = Kerbin
			openUT = 23203.0
			closeUT = 24000.0
			openAtExport = True
			frames = 40
			warp1x = 0
			warpPhys = 0
			warp100 = 40
			warp1000 = 0
			warpHigh = 0
			maxUtStep = 8.0
			markerDecision = True
		}
	}
}
"""


# --- review-pass fixture builders ------------------------------------------
#
# One unit-A dwell shortened so cycle 0 carries a 1000 s dark window, far wider
# than that cycle's 5 s warp resolution. Every RC-COVER cell below is this one
# mutation plus one extra record, so what each cell proves is the effect of THAT
# record and nothing else.
COVER_GAP = ("openUT = 10000.0\n\t\t\tcloseUT = 12000.0",
             "openUT = 10000.0\n\t\t\tcloseUT = 11000.0")


def ratified_skip(pid, first_ut, last_ut, reason="no-conic", count=3):
    """One OBSERVED.RATIFIED_SKIP hull, ready to insert at the end-of-OBSERVED
    anchor. Note the shape the rule has to live with: a bracket plus a COUNT,
    never the intervals themselves."""
    return ("\t\tRATIFIED_SKIP\n\t\t{\n\t\t\tpid = %s\n\t\t\treason = %s\n"
            "\t\t\tfirstUT = %s\n\t\t\tlastUT = %s\n\t\t\tcount = %s\n\t\t}\n%s"
            % (pid, reason, first_ut, last_ut, count, ANCHOR_OBSERVED_END))


def truncated_record(section, pid=0, kind="family-cap", dropped=5):
    return ("\t\tTRUNCATED\n\t\t{\n\t\t\tsection = %s\n\t\t\tpid = %s\n"
            "\t\t\tkind = %s\n\t\t\tdroppedCount = %s\n\t\t}\n%s"
            % (section, pid, kind, dropped, ANCHOR_OBSERVED_END))


def rules_for(text, block=None):
    snap = rc.parse_render_manifest(fill(text))
    return snap, rc.evaluate_rules(snap, block)


def fails(findings, rule_id=None):
    return [f for f in findings
            if f.level == rc.LEVEL_FAIL and (rule_id is None or f.rule_id == rule_id)]


# ---------------------------------------------------------------------------
# Vocabulary / table anti-vacuity.
# ---------------------------------------------------------------------------


class RatifiedTableTests(unittest.TestCase):
    """The tables are the AUTHORITY. An exact pin here is what makes an RC-CONST
    red mean "the product moved" instead of "somebody edited the checker"."""

    def test_ratified_tolerances_pinned_exactly(self):
        self.assertEqual({
            "PhaseSeamClassifier.DefaultTangentToleranceRadians": 0.1,
            "CrossMemberSeamStitcher.TangentToleranceRadians": 0.1,
            "SeamEndpointOracle.DefaultRatioTolerance": 1.005,
            "GhostTrajectoryPolylineRenderer.BridgeMergeSampleCount": 60.0,
            "GhostTrajectoryPolylineRenderer.BridgeMaxAngleRadians": 0.7853981633974483,
            "GhostTrajectoryPolylineRenderer.BridgeMeetFloorRadians": 0.0017453292519943296,
            "GhostTrajectoryPolylineRenderer.BridgeMaxSeamGapSeconds": 120.0,
            "GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds": 1.0,
            "GhostTrajectoryPolylineRenderer.AnchorMaxResidualKm": 50.0,
            "GhostTrajectoryPolylineRenderer.AnchorMaxRelResidual": 0.05,
            "ShadowRenderDriver.SeedFreshnessFrames": 2.0,
            "GhostOrbitLinePatch.PolylineReleaseGraceSeconds": 1.5,
            "GhostTrajectoryPolylineRenderer.TangentSeamConicSampleDtSeconds": 1.0,
            "DescentTrigger.DefaultSeamEpsSeconds": 1.0,
            "ReaimLoiterCompressor.DefaultKeepRevs": 1.0,
            "ReaimLoiterCompressor.DefaultAStepRelThreshold": 0.05,
            "ReaimLoiterCompressor.DefaultContiguityEpsilonSeconds": 1.0,
            "ReaimLoiterCompressor.DefaultSameOrbitRelThreshold": 0.001,
            "DestinationArrivalSolver.MaxJointHoldWholePeriods": 64.0,
        }, rc.RATIFIED_TOLERANCES)

    def test_the_alias_pair_agrees_with_its_canonical_row(self):
        for alias, canonical in rc.RATIFIED_ALIAS_PAIRS:
            self.assertEqual(rc.RATIFIED_TOLERANCES[alias],
                             rc.RATIFIED_TOLERANCES[canonical])

    def test_accessors_raise_on_an_unknown_key(self):
        with self.assertRaises(ValueError):
            rc.ratified_tolerance("NoSuchConstant")
        with self.assertRaises(ValueError):
            rc.body_rotation_period("Kerbol")
        with self.assertRaises(ValueError):
            rc.body_orbital_period("Kerbol")

    def test_stock_body_rows_are_the_cited_ones_only(self):
        # Every row cites a committed in-repo source in its comment; the SET is
        # pinned so an uncited addition reds here rather than in a flight.
        self.assertEqual({"Kerbin", "Mun"},
                         set(rc.STOCK_BODY_ROTATION_PERIOD_SECONDS))
        self.assertEqual({"Mun", "Minmus", "Ike", "Laythe", "Gilly"},
                         set(rc.STOCK_BODY_ORBITAL_PERIOD_SECONDS))
        # The Mun is tidally locked: V23M:194 states rotation == orbital exactly.
        self.assertEqual(rc.body_rotation_period("Mun"),
                         rc.body_orbital_period("Mun"))

    def test_every_rule_id_carries_a_non_empty_cited_contract(self):
        self.assertEqual(set(rc.RULE_IDS), set(rc.RULE_CITED_CONTRACTS))
        for rule_id in rc.RULE_IDS:
            self.assertTrue(rc.RULE_CITED_CONTRACTS[rule_id].strip(),
                            "rule %s cites nothing" % rule_id)

    def test_a_finding_without_a_cited_contract_cannot_be_constructed(self):
        with self.assertRaises(ValueError):
            rc.RenderComposeFinding(rule_id=rc.RULE_SEAM, level=rc.LEVEL_FAIL,
                                    target="t", message="m", cited_contract="")
        with self.assertRaises(ValueError):
            rc.RenderComposeFinding(rule_id=rc.RULE_SEAM, level="LOUD",
                                    target="t", message="m", cited_contract="c")
        with self.assertRaises(ValueError):
            rc.RenderComposeFinding(rule_id="", level=rc.LEVEL_FAIL,
                                    target="t", message="m", cited_contract="c")

    def test_every_finding_the_fixtures_produce_cites_something(self):
        texts = [POSITIVE_MANIFEST,
                 variant(("openUT = 12000.0", "openUT = 13000.0")),
                 variant(("lengthSeconds = 300.0", "lengthSeconds = 320.0")),
                 variant(("angleRad = 0.05", "angleRad = 0.25")),
                 variant(("recordedDockUT = 800.0", "recordedDockUT = 600.0")),
                 variant(("kind = reaim-window", "kind = mystery-event"))]
        seen = 0
        for text in texts:
            _snap, (findings, _u, _m) = rules_for(text)
            for f in findings:
                self.assertTrue(f.cited_contract.strip())
                self.assertTrue(f.message.strip())
                seen += 1
        self.assertGreater(seen, 10, "anti-vacuity: the fixtures produced almost "
                                     "no findings, so this cell proved nothing")


# ---------------------------------------------------------------------------
# Clock math. Hand-computed values, including every edge case the transcription
# in .scout/plan-surface.md section 5.2 calls out.
# ---------------------------------------------------------------------------


class ClockMathTests(unittest.TestCase):

    def test_arrival_align_hold_normalises_into_the_period(self):
        self.assertAlmostEqual(300.0, rc.arrival_align_hold(1300.0, 1000.0, 500.0))
        # A recorded arrival BEFORE the live entry still normalises forward.
        self.assertAlmostEqual(200.0, rc.arrival_align_hold(1000.0, 1300.0, 500.0))
        self.assertAlmostEqual(0.0, rc.arrival_align_hold(1500.0, 1000.0, 500.0))

    def test_arrival_align_hold_is_zero_on_a_degenerate_period(self):
        for bad in (0.0, -10.0, float("nan"), float("inf")):
            self.assertEqual(0.0, rc.arrival_align_hold(1300.0, 1000.0, bad))
        self.assertEqual(0.0, rc.arrival_align_hold(float("nan"), 1000.0, 500.0))

    def test_per_loop_arrival_hold_w0_fence(self):
        # The 13b regression fence: w0 <= 0 returns w0 UNCHANGED, not 0.0.
        self.assertEqual(0.0, rc.per_loop_arrival_hold(0.0, 5, 4000.0, 500.0))
        self.assertEqual(-7.0, rc.per_loop_arrival_hold(-7.0, 5, 4000.0, 500.0))
        # A degenerate align period also returns w0 unchanged.
        for bad in (0.0, -1.0, float("nan"), float("inf")):
            self.assertEqual(100.0, rc.per_loop_arrival_hold(100.0, 3, 4000.0, bad))

    def test_per_loop_arrival_hold_walks_the_cadence_remainder(self):
        # cadence % align == 0 => the hold never moves.
        for n in range(4):
            self.assertAlmostEqual(
                100.0, rc.per_loop_arrival_hold(100.0, n, 4000.0, 500.0))
        # cadence % align == 100 => the hold walks BACKWARDS 100 s per cycle and
        # wraps POSITIVELY; C#'s signed % would go negative without the double mod.
        self.assertAlmostEqual(150.0, rc.per_loop_arrival_hold(150.0, 0, 1100.0, 500.0))
        self.assertAlmostEqual(50.0, rc.per_loop_arrival_hold(150.0, 1, 1100.0, 500.0))
        self.assertAlmostEqual(450.0, rc.per_loop_arrival_hold(150.0, 2, 1100.0, 500.0))
        for n in range(6):
            val = rc.per_loop_arrival_hold(150.0, n, 1100.0, 500.0)
            self.assertGreaterEqual(val, 0.0)
            self.assertLess(val, 500.0)

    def test_circular_phase_error_takes_the_short_way_round(self):
        self.assertAlmostEqual(100.0, rc.circular_phase_error(100.0, 1000.0))
        self.assertAlmostEqual(100.0, rc.circular_phase_error(900.0, 1000.0))
        self.assertAlmostEqual(500.0, rc.circular_phase_error(500.0, 1000.0))
        self.assertAlmostEqual(0.0, rc.circular_phase_error(2000.0, 1000.0))
        for bad in (0.0, -1.0, float("nan"), float("inf")):
            self.assertEqual(0.0, rc.circular_phase_error(100.0, bad))

    def test_per_loop_joint_hold_first_hit_wins(self):
        # delta = 0 + 0*1000 + 100 = 100; one 500 s station period lands on 600,
        # whose phase error against a 300 s rotation is 0 <= tol.
        got = rc.per_loop_joint_hold(w0=100.0, n=0, cadence=1000.0, t_station=500.0,
                                     t_rot=300.0, tol=1.0, entry_offset0=0.0, max_k=8)
        self.assertAlmostEqual(600.0, got)

    def test_per_loop_joint_hold_falls_back_to_the_bounded_best(self):
        got = rc.per_loop_joint_hold(w0=100.0, n=0, cadence=1000.0, t_station=500.0,
                                     t_rot=3000.0, tol=1.0, entry_offset0=8700.0,
                                     max_k=64)
        # Nothing within budget brings the error under 1 s, so the DEFENSIVE
        # bounded-best is returned rather than an unbounded search.
        self.assertAlmostEqual(100.0, got)

    def test_per_loop_joint_hold_degenerates_to_the_base_hold(self):
        base = rc.per_loop_arrival_hold(100.0, 2, 1000.0, 500.0)
        for override in (dict(t_rot=0.0), dict(t_rot=float("nan")),
                         dict(tol=float("nan")), dict(tol=-1.0), dict(max_k=0),
                         dict(entry_offset0=float("nan"))):
            args = dict(w0=100.0, n=2, cadence=1000.0, t_station=500.0,
                        t_rot=300.0, tol=1.0, entry_offset0=0.0, max_k=8)
            args.update(override)
            self.assertAlmostEqual(base, rc.per_loop_joint_hold(**args))

    def test_compress_and_decompress_span_ut(self):
        cuts = [rc.LoiterCut(start_ut=1200.0, length_seconds=300.0)]
        self.assertAlmostEqual(1100.0, rc.compress_span_ut(1100.0, cuts))
        self.assertAlmostEqual(1200.0, rc.compress_span_ut(1200.0, cuts))
        # PARTIAL credit inside the cut: a mid-cut UT maps back to the cut start.
        self.assertAlmostEqual(1200.0, rc.compress_span_ut(1350.0, cuts))
        self.assertAlmostEqual(1400.0, rc.compress_span_ut(1700.0, cuts))
        self.assertAlmostEqual(1500.0, rc.compress_span_ut(1800.0, cuts))
        self.assertAlmostEqual(1700.0, rc.decompress_span_ut(1400.0, cuts))
        self.assertAlmostEqual(1100.0, rc.decompress_span_ut(1100.0, cuts))

    def test_compressed_span_ignores_a_cut_that_swallows_the_span(self):
        self.assertAlmostEqual(1000.0, rc.compressed_span_seconds(
            1000.0, 2000.0, [rc.LoiterCut(1200.0, 5000.0)]))
        self.assertAlmostEqual(1000.0, rc.compressed_span_seconds(1000.0, 2000.0, []))
        self.assertAlmostEqual(700.0, rc.compressed_span_seconds(
            1000.0, 2000.0, [rc.LoiterCut(1200.0, 300.0)]))

    def test_apply_hold_to_phase_three_regions(self):
        self.assertAlmostEqual(50.0, rc.apply_hold_to_phase(50.0, 100.0, 30.0))
        self.assertAlmostEqual(100.0, rc.apply_hold_to_phase(100.0, 100.0, 30.0))
        self.assertAlmostEqual(100.0, rc.apply_hold_to_phase(115.0, 100.0, 30.0))
        self.assertAlmostEqual(100.0, rc.apply_hold_to_phase(130.0, 100.0, 30.0))
        self.assertAlmostEqual(120.0, rc.apply_hold_to_phase(150.0, 100.0, 30.0))
        self.assertAlmostEqual(150.0, rc.apply_hold_to_phase(150.0, 100.0, 0.0))
        self.assertAlmostEqual(150.0, rc.apply_hold_to_phase(150.0, 100.0,
                                                            float("nan")))

    def test_apply_loiter_extension_wraps_inside_the_insertion(self):
        self.assertAlmostEqual(
            50.0, rc.apply_loiter_extension(50.0, 100.0, 300.0, 150.0))
        # Inside the insertion the phase WRAPS on the parking period:
        # 100 + ((200 - 100) mod 150) = 200, and 100 + (150 mod 150) = 100.
        self.assertAlmostEqual(
            200.0, rc.apply_loiter_extension(200.0, 100.0, 300.0, 150.0))
        self.assertAlmostEqual(
            100.0, rc.apply_loiter_extension(250.0, 100.0, 300.0, 150.0))
        self.assertAlmostEqual(
            200.0, rc.apply_loiter_extension(500.0, 100.0, 300.0, 150.0))
        self.assertAlmostEqual(
            500.0, rc.apply_loiter_extension(500.0, 100.0, 0.0, 150.0))

    def test_per_loop_launch_advance_is_a_sawtooth_not_a_drift(self):
        vals = [rc.per_loop_launch_advance(10000.0, 1000.0, n, 4000.0, 3000.0)
                for n in range(6)]
        # off_n = 9000 + n*4000, mod 3000 -> 0, 1000, 2000, 0, 1000, 2000
        self.assertEqual([0.0, 1000.0, 2000.0, 0.0, 1000.0, 2000.0], vals)
        for v in vals:
            self.assertGreaterEqual(v, 0.0)
            self.assertLess(v, 3000.0)

    def test_per_loop_launch_advance_takes_the_absolute_period(self):
        # abs() is PadAlignLaunch's retrograde handling, not defensive tidying.
        self.assertAlmostEqual(
            rc.per_loop_launch_advance(10000.0, 1000.0, 1, 4000.0, 3000.0),
            rc.per_loop_launch_advance(10000.0, 1000.0, 1, 4000.0, -3000.0))
        for bad in (0.0, float("nan"), float("inf")):
            self.assertEqual(0.0, rc.per_loop_launch_advance(
                10000.0, 1000.0, 1, 4000.0, bad))

    def test_capped_launch_advance_is_bounded_by_the_launching_cycle_slack(self):
        cuts = [rc.LoiterCut(1200.0, 300.0)]
        # slack = cadence - compressed - hold(win-1) = 4000 - 700 - 100 = 3200,
        # so a 1000 s raw advance passes through untouched.
        self.assertAlmostEqual(1000.0, rc.capped_launch_advance(
            10000.0, 1000.0, 2000.0, 4000.0, 1, 3000.0, cuts, 100.0, 500.0))
        # With the cadence barely above the compressed span the slack collapses.
        self.assertAlmostEqual(100.0, rc.capped_launch_advance(
            10000.0, 1000.0, 2000.0, 900.0, 1, 3000.0, cuts, 100.0, 500.0))

    def test_boundary_overlap_advance_is_gated_on_raw_exceeding_capped(self):
        cuts = [rc.LoiterCut(1200.0, 300.0)]
        raw = rc.per_loop_launch_advance(10000.0, 1000.0, 1, 4000.0, 3000.0)
        capped = rc.capped_launch_advance(10000.0, 1000.0, 2000.0, 4000.0, 1,
                                          3000.0, cuts, 100.0, 500.0)
        self.assertAlmostEqual(raw, capped)
        # Gate closed: the capped value is returned, never a blanket un-capping.
        self.assertAlmostEqual(capped, rc.boundary_overlap_advance(
            10000.0, 1000.0, 2000.0, 4000.0, 1, 3000.0, cuts, 100.0, 500.0))
        raw2 = rc.per_loop_launch_advance(10000.0, 1000.0, 1, 900.0, 3000.0)
        capped2 = rc.capped_launch_advance(10000.0, 1000.0, 2000.0, 900.0, 1,
                                           3000.0, cuts, 100.0, 500.0)
        self.assertGreater(raw2, capped2)
        self.assertAlmostEqual(raw2, rc.boundary_overlap_advance(
            10000.0, 1000.0, 2000.0, 900.0, 1, 3000.0, cuts, 100.0, 500.0))

    def test_clock_clamp_never_lets_a_hold_outrun_the_cadence(self):
        self.assertAlmostEqual(100.0, rc.clamp_hold_to_cycle(100.0, 700.0, 4000.0))
        self.assertAlmostEqual(200.0, rc.clamp_hold_to_cycle(1000.0, 700.0, 900.0))
        self.assertAlmostEqual(0.0, rc.clamp_hold_to_cycle(1000.0, 900.0, 700.0))

    def test_rotation_aligned_trigger_lands_in_the_first_period(self):
        trig = rc.rotation_aligned_trigger(10400.0, 1700.0, 3000.0)
        self.assertAlmostEqual(10700.0, trig)
        self.assertGreaterEqual(trig, 10400.0)
        self.assertLess(trig, 10400.0 + 3000.0)
        for bad in (0.0, -1.0, float("nan"), float("inf")):
            self.assertTrue(math.isnan(
                rc.rotation_aligned_trigger(10400.0, 1700.0, bad)))

    def test_compute_descent_timing_matches_the_hand_derivation(self):
        cuts = [rc.LoiterCut(1200.0, 300.0)]
        conic, entry, trigger = rc.compute_descent_timing(
            0, 10000.0, 4000.0, 1000.0, 1700.0, 3000.0, 0.0, cuts)
        self.assertAlmostEqual(1700.0, conic)
        self.assertAlmostEqual(10400.0, entry)
        self.assertAlmostEqual(10700.0, trigger)
        _c, entry1, trigger1 = rc.compute_descent_timing(
            1, 10000.0, 4000.0, 1000.0, 1700.0, 3000.0, 0.0, cuts)
        self.assertAlmostEqual(14400.0, entry1)
        self.assertAlmostEqual(16700.0, trigger1)

    def test_descent_congruence_residual_is_zero_by_construction(self):
        cuts = [rc.LoiterCut(1200.0, 300.0)]
        for n in range(4):
            _c, _e, trigger = rc.compute_descent_timing(
                n, 10000.0, 4000.0, 1000.0, 1700.0, 3000.0, 0.0, cuts)
            self.assertAlmostEqual(0.0, rc.descent_site_rotation_residual_deg(
                trigger, 1700.0, 3000.0))
        # A trigger nudged off the congruent instant reads a real residual.
        self.assertAlmostEqual(36.0, rc.descent_site_rotation_residual_deg(
            10700.0 + 300.0, 1700.0, 3000.0))
        # The same trigger is on the site when the window's S4 offset is those 300 s.
        self.assertAlmostEqual(0.0, rc.descent_site_rotation_residual_deg(
            10700.0 + 300.0, 1700.0, 3000.0, 300.0))

    def test_site_align_offset_seconds(self):
        self.assertAlmostEqual(750.0, rc.site_align_offset_seconds(90.0, 3000.0))
        self.assertAlmostEqual(0.0, rc.site_align_offset_seconds(360.0, 3000.0))
        self.assertAlmostEqual(2250.0, rc.site_align_offset_seconds(-90.0, 3000.0))
        for bad in (0.0, float("nan"), float("inf")):
            self.assertEqual(0.0, rc.site_align_offset_seconds(90.0, bad))

    def test_launch_residual_seam_deg_wraps_into_zero_360(self):
        self.assertAlmostEqual(
            120.0, rc.launch_residual_seam_deg(1000.0, 0.0, 3000.0))
        self.assertAlmostEqual(0.0, rc.launch_residual_seam_deg(3000.0, 0.0, 3000.0))
        self.assertTrue(math.isnan(rc.launch_residual_seam_deg(1.0, 0.0, 0.0)))

    def test_descent_window_end_ut(self):
        self.assertAlmostEqual(10950.0,
                               rc.descent_window_end_ut(10700.0, 1950.0, 1700.0))

    def test_whole_multiple_snap_tolerance(self):
        self.assertIs(True, rc.is_whole_multiple(300.0, 150.0))
        self.assertIs(True, rc.is_whole_multiple(300.0 + 1e-8, 150.0))
        self.assertIs(False, rc.is_whole_multiple(320.0, 150.0))
        self.assertIsNone(rc.is_whole_multiple(300.0, 0.0))
        self.assertIsNone(rc.is_whole_multiple(300.0, float("nan")))

    def test_leg_within_dock_clip_tests_the_start_only(self):
        # The END UT is deliberately not consulted: the dock-derived excluded
        # interval keys trim whole members.
        self.assertTrue(rc.leg_within_dock_clip(700.0, 800.0))
        self.assertFalse(rc.leg_within_dock_clip(800.0, 800.0))
        self.assertFalse(rc.leg_within_dock_clip(900.0, 800.0))
        self.assertTrue(rc.leg_within_dock_clip(900.0, 0.0))
        self.assertTrue(rc.leg_within_dock_clip(900.0, -1.0))


# ---------------------------------------------------------------------------
# Parsing, including the adversarial mutations.
# ---------------------------------------------------------------------------


class ParseTests(unittest.TestCase):

    def test_positive_fixture_parses_every_section(self):
        s = build(POSITIVE_MANIFEST)
        self.assertTrue(s.parsed, s.error)
        self.assertEqual("", s.error)
        self.assertEqual(1, s.schema_version)
        self.assertEqual("verb", s.export_reason)
        self.assertEqual("FLIGHT", s.scene)
        self.assertIs(True, s.env_armed)
        self.assertIs(True, s.map_render_tracing_on)
        # Anti-vacuity FLOOR: the counts below are what makes every rule cell
        # below a measurement instead of a walk over an empty snapshot.
        self.assertEqual(len(rc.RATIFIED_TOLERANCES), len(s.constants))
        self.assertEqual((), s.constants_unparsed)
        self.assertEqual(2, len(s.units))
        self.assertEqual(2, len(s.chain_builds))
        self.assertEqual(8, len(s.dwells))
        self.assertEqual(0, len(s.open_dwells))
        self.assertEqual(2, len(s.transitions))
        self.assertEqual(1, len(s.seam_tangents))
        self.assertEqual(1, len(s.seam_endpoints))
        self.assertEqual(11, len(s.clock_events))
        self.assertEqual(1, len(s.line_branches))
        self.assertEqual(4, len(s.ownership_changes))
        self.assertEqual((), s.unknown_observed_sections)

    def test_plan_unit_fields_round_trip(self):
        unit = build(POSITIVE_MANIFEST).units[0]
        self.assertEqual("Flight", unit.host)
        self.assertEqual(0, unit.owner_index)
        self.assertAlmostEqual(4000.0, unit.cadence_seconds)
        self.assertAlmostEqual(1000.0, unit.span_seconds)
        self.assertIs(True, unit.is_reaim)
        self.assertEqual(2, len(unit.members))
        self.assertEqual("recA1", unit.members[1].rec_id)
        self.assertEqual((rc.LoiterCut(1200.0, 300.0),), unit.loiter_cuts)
        self.assertEqual((1,), unit.descent_member_indices)
        self.assertIsNotNone(unit.reaim_schedule)
        self.assertIsNone(unit.route)
        self.assertIsNotNone(build(POSITIVE_MANIFEST).units[1].route)
        self.assertEqual(("k1", "k2"),
                         build(POSITIVE_MANIFEST).units[1].route.excluded_interval_keys)

    def test_a_torn_file_is_a_named_fault_not_zero_records(self):
        torn = fill(POSITIVE_MANIFEST)[:len(fill(POSITIVE_MANIFEST)) // 2]
        s = rc.parse_render_manifest(torn)
        self.assertFalse(s.parsed)
        self.assertTrue(s.error)
        self.assertEqual((), s.dwells)

    def test_an_empty_file_is_a_named_fault_not_a_clean_zero_parse(self):
        # A zero-byte file is trivially brace-balanced, so without the
        # RENDER_MANIFEST root check it would read as a clean all-zero manifest.
        for text in ("", "   \n\n\t", None):
            s = rc.parse_render_manifest(text)
            self.assertFalse(s.parsed, repr(text))
            self.assertIn("RENDER_MANIFEST", s.error)

    def test_a_non_manifest_file_is_a_named_fault(self):
        s = rc.parse_render_manifest("GAME\n{\n\tversion = 1.12.5\n}\n")
        self.assertFalse(s.parsed)
        self.assertIn("no top-level RENDER_MANIFEST node", s.error)

    def test_two_manifest_roots_are_a_writer_contract_violation(self):
        s = rc.parse_render_manifest(fill(POSITIVE_MANIFEST) * 2)
        self.assertFalse(s.parsed)
        self.assertIn("2 RENDER_MANIFEST nodes", s.error)

    def test_unbalanced_braces_are_a_defined_parse_fault(self):
        s = rc.parse_render_manifest(fill(POSITIVE_MANIFEST) + "}\n")
        self.assertFalse(s.parsed)
        self.assertTrue(s.error)

    def test_open_at_export_dwell_is_kept_out_of_the_closed_population(self):
        # The shipped writer marks an open dwell with `openAtExport = True` on an
        # ordinary DWELL node. A half-observed interval must not count toward a
        # coverage union or an anti-vacuity floor.
        text = variant(("\t\t\tmarkerDecision = True\n\t\t\tmarkerTracedPath = False\n"
                        "\t\t\tmarkerPolyline = False\n\t\t\tmarkerIconSuppressed = False\n"
                        "\t\t}\n\t\tDWELL\n\t\t{\n\t\t\tpid = 5001\n"
                        "\t\t\trecId = recA0\n\t\t\tcommittedIndex = 0\n"
                        "\t\t\tchainSignature = sigA\n\t\t\tsegmentIndex = 0\n"
                        "\t\t\tphaseKind = ascent\n\t\t\ttreatment = TracedPath\n"
                        "\t\t\tvisible = True\n\t\t\tcoverage = InSegment\n"
                        "\t\t\tframeBody = Kerbin\n\t\t\townerIndex = 0\n"
                        "\t\t\topenUT = 14000.0",
                        "\t\t\tmarkerDecision = True\n\t\t\tmarkerTracedPath = False\n"
                        "\t\t\tmarkerPolyline = False\n\t\t\tmarkerIconSuppressed = False\n"
                        "\t\t}\n\t\tDWELL\n\t\t{\n\t\t\topenAtExport = True\n"
                        "\t\t\tpid = 5001\n"
                        "\t\t\trecId = recA0\n\t\t\tcommittedIndex = 0\n"
                        "\t\t\tchainSignature = sigA\n\t\t\tsegmentIndex = 0\n"
                        "\t\t\tphaseKind = ascent\n\t\t\ttreatment = TracedPath\n"
                        "\t\t\tvisible = True\n\t\t\tcoverage = InSegment\n"
                        "\t\t\tframeBody = Kerbin\n\t\t\townerIndex = 0\n"
                        "\t\t\topenUT = 14000.0"))
        s = build(text)
        self.assertTrue(s.parsed, s.error)
        self.assertEqual(7, len(s.dwells))
        self.assertEqual(1, len(s.open_dwells))
        self.assertTrue(s.open_dwells[0].is_open)

    def test_positions_absent_when_the_probe_never_sampled(self):
        s = build(POSITIVE_MANIFEST)
        with_pos = [d for d in s.dwells if d.open_position is not None]
        without = [d for d in s.dwells if d.open_position is None]
        self.assertTrue(with_pos)
        self.assertTrue(without)
        self.assertEqual("Kerbin", with_pos[0].open_position.body)
        self.assertAlmostEqual(100.0, with_pos[0].open_position.x)

    def test_phase_kind_tokens_and_names_both_normalise(self):
        self.assertEqual("HeliocentricTransfer",
                         rc._normalize_phase_kind("heliocentric-transfer"))
        self.assertEqual("HeliocentricTransfer",
                         rc._normalize_phase_kind("HeliocentricTransfer"))
        self.assertEqual("Hold", rc._normalize_phase_kind("hold"))
        self.assertEqual("None", rc._normalize_phase_kind("none"))
        # An unrecognised spelling stays VERBATIM so it reaches RC-UNKNOWN.
        self.assertEqual("wat", rc._normalize_phase_kind("wat"))
        self.assertEqual("Synthesized", rc._normalize_provenance("synthesized"))


class CSharpWriterFixtureTests(unittest.TestCase):
    """Reconciliation against the SHIPPED C# writer's own sample output.

    ``Source/Parsek.Tests/Fixtures/RenderManifest/sample-manifest.txt`` carries
    one record of every node kind and is drift-pinned on the C# side by
    ``RenderManifestSampleFixtureTests``. Reading the REAL file (rather than a
    hand-copy) is what makes this a reconciliation: a writer change that renames
    a key or flips a token's casing reds HERE.

    The sample's NUMBERS are illustrative, not a clean run (its tangent angle
    0.2345 exceeds the 0.1 tolerance on purpose), so this asserts the PARSE and
    that the rule set runs over it - never that it is finding-free."""

    def setUp(self):
        import os
        lib_dir = os.path.dirname(os.path.abspath(__file__))
        repo_root = os.path.dirname(os.path.dirname(lib_dir))
        self.path = os.path.join(repo_root, "Source", "Parsek.Tests", "Fixtures",
                                 "RenderManifest", "sample-manifest.txt")

    def _snapshot(self):
        with open(self.path, "r", encoding="utf-8") as fh:
            return rc.parse_render_manifest(fh.read())

    def test_the_shipped_sample_parses_every_node_kind(self):
        s = self._snapshot()
        self.assertTrue(s.parsed, s.error)
        self.assertEqual(1, s.schema_version)
        self.assertEqual("TRACKSTATION", s.scene)
        self.assertEqual(1, len(s.units))
        self.assertEqual(1, len(s.chain_builds))
        self.assertEqual(1, len(s.dwells))
        self.assertEqual(1, len(s.open_dwells))     # openAtExport = True
        self.assertEqual(1, len(s.transitions))
        self.assertEqual(1, len(s.seam_tangents))
        self.assertEqual(1, len(s.seam_endpoints))
        # 6 base kinds + TWO hold-engage / hold-release PAIRS: the review pass
        # replaced the frame-step stationarity test with stall accumulation, so
        # more than one run per (owner, cycle) is legal and the fixture pins that
        # shape (both pairs on cycle 1, ordinals 0 and 1).
        self.assertEqual(10, len(s.clock_events))
        self.assertEqual(2, len(s.line_branches))
        self.assertEqual(2, len(s.ownership_changes))
        self.assertEqual(1, len(s.ratified_skips))
        self.assertEqual(1, len(s.clock_defers))
        self.assertEqual(1, len(s.truncated))
        self.assertEqual((), s.unknown_observed_sections)
        # STANDALONE ANOMALY_ECHO (parent = OBSERVED), two records - and the
        # DWELL-nested aggregate of the same node NAME stays where it was. The
        # two are told apart by parent, never by name.
        self.assertEqual(2, len(s.anomaly_echoes))
        self.assertEqual(["100000", "route-0001"],
                         sorted(e.pid_key for e in s.anomaly_echoes))
        self.assertEqual((("rigid-seam-tangent-discontinuity", 1),),
                         s.dwells[0].anomaly_echoes)

    def test_the_standalone_anomaly_echo_is_a_modelled_record_not_an_unknown(self):
        # It arrived in the review pass; before it was modelled the whole record
        # reached RC-UNKNOWN as "a record type no rule claimed".
        s = self._snapshot()
        findings, _u, _m = rc.evaluate_rules(s, None)
        self.assertEqual([], [f for f in fails(findings, rc.RULE_UNKNOWN)
                              if "ANOMALY_ECHO" in f.target])
        facets = rc.observed_composition_facets(s)[rc.RENDER_COMPOSITION_BLOCK]
        self.assertEqual({"polyline-orbit-overlap": 1,
                          "rigid-seam-tangent-discontinuity": 1},
                         facets["anomalyEchoes"])

    def test_every_ratified_constant_is_exported_and_within_tolerance(self):
        # The .NET "R" format writes 17 significant digits
        # (0.78539816339744828), which is the SAME double as the table's
        # 0.7853981633974483 - hence math.isclose, never string equality.
        s = self._snapshot()
        for name, expected in rc.RATIFIED_TOLERANCES.items():
            self.assertIn(name, s.constants, name)
            self.assertTrue(math.isclose(s.constants[name], expected,
                                         rel_tol=rc.CONSTANT_REL_TOLERANCE),
                            "%s: %r vs %r" % (name, s.constants[name], expected))
        _f, _u, _m = rc.evaluate_rules(s, None)
        self.assertEqual([], fails(_f, rc.RULE_CONST))

    def test_the_shipped_token_vocabularies_are_all_recognised(self):
        # Casing is MIXED BY SOURCE: spine chain phases carry lowercase
        # PhaseKind tokens while treatment / coverage / descent detailS
        # are PascalCase enum .ToString(). Nothing here may reach RC-UNKNOWN.
        s = self._snapshot()
        findings, _u, _m = rc.evaluate_rules(s, None)
        self.assertEqual([], fails(findings, rc.RULE_UNKNOWN),
                         [f.as_text() for f in fails(findings, rc.RULE_UNKNOWN)])
        self.assertEqual("Ascent", s.chain_builds[0].phases[0].kind)
        self.assertEqual("Recorded", s.chain_builds[0].phases[0].provenance)
        self.assertEqual("Ascent", s.dwells[0].phase_kind)
        self.assertEqual("TracedPath", s.dwells[0].treatment)
        self.assertEqual("InSegment", s.dwells[0].coverage)
        self.assertEqual("Inside", s.line_branches[1].coverage)

    def test_the_shipped_sample_reaches_the_rules_and_reports_its_defects(self):
        s = self._snapshot()
        findings, unevaluable, _m = rc.evaluate_rules(s, None)
        rules = {f.rule_id for f in fails(findings)}
        # The sample's illustrative numbers exercise these paths on purpose.
        self.assertIn(rc.RULE_SEAM, rules)
        self.assertIn(rc.RULE_DESCENT, rules)    # residual 0.0004 deg
        # Its TRUNCATED DWELL row makes coverage DEFINED-UNEVALUABLE, not unknown.
        self.assertIn("truncated-section-dwell", unevaluable)
        self.assertEqual([], fails(findings, rc.RULE_UNKNOWN))

    def test_the_decimated_kind_token_is_the_one_the_writer_declares(self):
        # A CROSS-LANGUAGE token, so it needs a cross-language pin: the C# writer
        # stamps the kind and the Python ledger reads it to tell a thinned section
        # from a cut-off one. A rename on either side alone silently degrades every
        # decimated section back into a cliff, and nothing else would notice.
        #
        # The match is anchored on the DECLARATION (`const string <name> = "..."`),
        # not on the bare identifier, so the doc comments that name the constant in
        # `<see cref="..."/>` cannot satisfy it.
        import os
        import re
        lib_dir = os.path.dirname(os.path.abspath(__file__))
        repo_root = os.path.dirname(os.path.dirname(lib_dir))
        path = os.path.join(repo_root, "Source", "Parsek", "MapRender",
                            "RenderCompositionManifest.cs")
        with open(path, "r", encoding="utf-8") as fh:
            source = fh.read()
        declared = re.findall(
            r'const\s+string\s+SeamEndpointDecimatedKind\s*=\s*"([^"]+)"', source)
        self.assertEqual(1, len(declared),
                         "expected exactly one SeamEndpointDecimatedKind "
                         "declaration in %s, found %r" % (path, declared))
        self.assertIn(declared[0], rc.TRUNCATED_DECIMATED_KINDS)

    def test_the_descent_event_owner_index_is_the_member_not_the_unit(self):
        # Shipped convention: a descent-phase CLOCK_EVENT names its DESCENT
        # MEMBER index in ownerIndex (6 here) while the unit's ownerIndex is 4.
        # Resolving through the unit's owner would match nothing and silently
        # drop the whole descent leg.
        s = self._snapshot()
        unit = s.units[0]
        self.assertEqual(4, unit.owner_index)
        self.assertEqual((6, 7), unit.descent_member_indices)
        ev = [e for e in s.clock_events if e.kind == "descent-phase"][0]
        self.assertEqual(6, ev.owner_index)
        self.assertIn(ev.owner_index, unit.descent_member_indices)
        findings, unevaluable, _m = rc.evaluate_rules(s, None)
        self.assertNotIn("descent-primitives-absent", unevaluable)
        self.assertTrue([f for f in fails(findings, rc.RULE_DESCENT)])


# ---------------------------------------------------------------------------
# Rule behaviour: one positive reading and one violating fixture per defect
# class. The anchor every violating cell leans on is that the POSITIVE fixture
# produces ZERO FAIL and ZERO WARN findings, so a red below is attributable to
# the one line the variant changed.
# ---------------------------------------------------------------------------

# Insertion anchors, each unique in POSITIVE_MANIFEST.
ANCHOR_OBSERVED_END = "\t}\n}\n"
ANCHOR_LAST_OWNERSHIP = (
    "\t\t\trecId = recA0\n\t\t\tut = 16000.0\n\t\t\tevent = disappear")


class PositiveReadingTests(unittest.TestCase):

    def test_the_positive_fixture_produces_no_fail_and_no_warn(self):
        _s, (findings, _u, _m) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual([], [f.as_text() for f in findings
                              if f.level in (rc.LEVEL_FAIL, rc.LEVEL_WARN)])

    def test_the_positive_fixture_still_reports_the_qual_trend_rows(self):
        _s, (findings, _u, _m) = rules_for(POSITIVE_MANIFEST)
        quals = {f.target for f in findings if f.rule_id == rc.RULE_QUAL}
        self.assertEqual({"seam.tangent", "seam.endpoint", "hold.arrival",
                          "hold.observed", "descent.siteRotationResidual"}, quals)

    def test_the_positive_fixture_names_its_unevaluable_clauses(self):
        # Defined-unevaluable is neither a pass nor a red: every one of these is a
        # POSITIVE statement about what the manifest cannot answer.
        #
        # Schema v1.1 retired FOUR of the five this fixture used to carry - the hold
        # pair, the recorded-clock dwell stamps and the descent head made RC-HOLD
        # leg 2, RC-CUT containment, RC-DESCENT's head clauses and RC-WARP's hold
        # half evaluable. What remains is a genuine gap in the fixture's own data,
        # not in the schema: its synthetic 3000 s destination rotation period
        # belongs to no body the ratified table carries, and the verifier declines
        # to assert that only the listed bodies exist.
        _s, (_f, unevaluable, _m) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual({"plan-primitive-body-unidentified": 1}, dict(unevaluable))
        for reason in unevaluable:
            self.assertIn(reason.split("-")[0],
                          {r.split("-")[0] for r in rc.UNEVALUABLE_REASONS})


class RuleViolationTests(unittest.TestCase):

    def test_rc_cover_reds_on_an_unexplained_dark_window(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("openUT = 12000.0", "openUT = 13000.0")))
        cover = fails(findings, rc.RULE_COVER)
        self.assertEqual(1, len(cover), [f.as_text() for f in findings])
        self.assertIn("unexplained dark window", cover[0].message)
        self.assertIn("1000", cover[0].message)

    def test_rc_cover_stays_silent_when_the_gap_is_below_the_warp_resolution(self):
        # Same gap shape, but the dwell's own maxUtStep says one frame stepped
        # further than the gap is wide, so the window is UNRESOLVABLE, not dark.
        _s, (findings, _u, _m) = rules_for(variant(
            ("openUT = 12000.0", "openUT = 13000.0"),
            ("maxUtStep = 5.0\n\t\t\topenBody = Kerbin",
             "maxUtStep = 4000.0\n\t\t\topenBody = Kerbin")))
        self.assertEqual([], fails(findings, rc.RULE_COVER))

    def test_a_clock_jump_widens_the_resolution_but_is_not_the_reported_frame_step(self):
        # The same gap in a dwell the clock was SET across: the recorder stamps the jump on
        # its own key, so the frame step stays the 5 s it was while the window the jump
        # explains is still unresolvable.
        manifest = variant(
            ("openUT = 12000.0", "openUT = 13000.0"),
            ("maxUtStep = 5.0\n\t\t\topenBody = Kerbin",
             "maxUtStep = 5.0\n\t\t\tjumpUtStep = 6846984.0\n\t\t\topenBody = Kerbin"))
        snapshot, (findings, _u, _m) = rules_for(manifest)
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        quality = rc.observed_composition_facets(snapshot)[
            rc.RENDER_COMPOSITION_BLOCK]["quality"]
        self.assertEqual(8.0, quality["maxUtStepSeconds"])
        self.assertEqual(6846984.0, quality["maxClockJumpSeconds"])

    def test_rc_cut_reds_on_a_non_whole_multiple(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("lengthSeconds = 300.0", "lengthSeconds = 320.0")))
        cut = fails(findings, rc.RULE_CUT)
        self.assertEqual(1, len(cut))
        self.assertIn("not a whole multiple", cut[0].message)
        # A cut length change also moves the compressed clock, so the descent
        # recomputation legitimately diverges too - the coupling is real and is
        # asserted rather than filtered, so a future decoupling reds here.
        self.assertTrue(fails(findings, rc.RULE_DESCENT))

    def test_rc_hold_reds_on_an_interior_gap_that_outlives_a_cycle(self):
        _s, (findings, _u, _m) = rules_for(variant(
            (ANCHOR_OBSERVED_END, OVERLONG_INTERIOR_GAP_DWELL)))
        hold = fails(findings, rc.RULE_HOLD)
        self.assertEqual(1, len(hold))
        self.assertIn("held-forever", hold[0].message)
        self.assertIn("5000", hold[0].message)

    def test_rc_hold_reds_on_an_unnormalised_w0(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("arrivalHoldSeconds = 100.0", "arrivalHoldSeconds = 900.0")))
        hold = fails(findings, rc.RULE_HOLD)
        self.assertTrue(hold)
        self.assertIn("not normalised", hold[0].message)

    def test_rc_seam_reds_on_a_tangent_outside_tolerance(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("angleRad = 0.05", "angleRad = 0.25")))
        seam = fails(findings, rc.RULE_SEAM)
        self.assertEqual(1, len(seam))
        self.assertIn("exceeds tolerance", seam[0].message)

    def test_rc_seam_reds_on_an_endpoint_ratio_outside_tolerance(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("ratio = 1.002", "ratio = 1.09")))
        seam = fails(findings, rc.RULE_SEAM)
        self.assertEqual(1, len(seam))
        self.assertIn("endpoint/SOI ratio", seam[0].message)

    def test_rc_seam_reds_when_a_body_change_is_classified_rigid(self):
        # PhaseSeamClassifier.Classify ranks a body change ABOVE rigid.
        _s, (findings, _u, _m) = rules_for(
            variant(("kind = flexible-soi", "kind = rigid")))
        seam = fails(findings, rc.RULE_SEAM)
        self.assertEqual(1, len(seam))
        self.assertIn("classified as a rigid seam", seam[0].message)
        self.assertIn("boundary=2", seam[0].target)

    # --- the V25M multi-boundary transition ---------------------------------
    #
    # `2026-08-26_1744` (V25M) is the first flight whose observation stream
    # WARPED CLEAN ACROSS an interior segment: the transition read 6 -> 8, so it
    # spanned boundary 7 (Sun -> Duna, correctly `flexible-soi`) AND boundary 8
    # (Duna -> Duna, correctly `rigid`). Wave-1 keyed the seam table on
    # `toSegmentIndex` and reported the boundary-8 `rigid` as a rigid-classified
    # Sun -> Duna body change - a verifier misread of a correct renderer.
    #
    # The two cells below are the same fixture shape with the LAST boundary's
    # kind as the only difference, which is what pins the fix to "read the
    # boundary the body actually changed at" rather than "stop looking".

    # Transition 0 -> 2 with the body change at boundary 1 (flexible-soi, right)
    # and boundary 2 rigid across a same-body pair (Mun -> Mun, also right).
    V25M_MULTI_BOUNDARY = (
        ("kind = heliocentric-transfer\n\t\t\t\tprovenance = synthesized"
         "\n\t\t\t\tbody = Kerbin",
         "kind = heliocentric-transfer\n\t\t\t\tprovenance = synthesized"
         "\n\t\t\t\tbody = Mun"),
        ("boundaryIndex = 1\n\t\t\t\tkind = rigid\n\t\t\t}\n\t\t\tSEAM\n\t\t\t{"
         "\n\t\t\t\tboundaryIndex = 2\n\t\t\t\tkind = flexible-soi",
         "boundaryIndex = 1\n\t\t\t\tkind = flexible-soi\n\t\t\t}\n\t\t\tSEAM"
         "\n\t\t\t{\n\t\t\t\tboundaryIndex = 2\n\t\t\t\tkind = rigid"),
        ("fromSegmentIndex = 1\n\t\t\ttoSegmentIndex = 2",
         "fromSegmentIndex = 0\n\t\t\ttoSegmentIndex = 2"),
    )

    def test_rc_seam_does_not_blame_the_last_boundary_of_a_warped_over_span(self):
        _s, (findings, _u, _m) = rules_for(variant(*self.V25M_MULTI_BOUNDARY))
        self.assertEqual([], fails(findings, rc.RULE_SEAM))

    def test_rc_seam_reds_at_the_interior_boundary_that_carried_the_body_change(self):
        # Same span, but now the Kerbin -> Mun boundary ITSELF is rigid. The
        # finding must name boundary 1, not the boundary the span ended at.
        pairs = list(self.V25M_MULTI_BOUNDARY)
        pairs[1] = (pairs[1][0],
                    "boundaryIndex = 1\n\t\t\t\tkind = rigid\n\t\t\t}\n\t\t\tSEAM"
                    "\n\t\t\t{\n\t\t\t\tboundaryIndex = 2\n\t\t\t\tkind = rigid")
        _s, (findings, _u, _m) = rules_for(variant(*pairs))
        seam = fails(findings, rc.RULE_SEAM)
        # BOTH fixture transitions traverse boundary 1 (0 -> 2 and 0 -> 1), so
        # both legitimately red; what the cell pins is that EVERY one of them
        # names boundary 1 and none of them names the boundary the span ended at.
        self.assertEqual(2, len(seam))
        for f in seam:
            self.assertIn("boundary=1", f.target)
            self.assertIn("body change Kerbin->Mun", f.message)

    def test_rc_seam_counts_an_unresolvable_multi_boundary_span_unevaluable(self):
        # A multi-boundary span whose PHASE list cannot reach the boundaries it
        # crossed. The observed endpoints name the ENDS of the span, so there is
        # nothing to attribute: counted, never guessed into a FAIL.
        tr = rc.Transition(pid=5001, ut=1.0, from_body="Kerbin", to_body="Mun",
                           from_segment_index=4, to_segment_index=6,
                           chain_signature="sigA")
        crossings = rc.transition_boundaries(tr, ())
        self.assertEqual([5, 6], [c.boundary_index for c in crossings])
        self.assertTrue(all(c.unresolved for c in crossings))
        self.assertEqual([], [c for c in crossings if c.body_changed])

    def test_transition_boundaries_names_no_boundary_for_a_retire_or_a_wrap(self):
        # `toSegmentIndex = -1` is the retire stamp (measured on V6M / V14M);
        # a backwards index is a loop wrap. Neither walked a chain boundary.
        for lo, hi in ((7, -1), (8, 0), (3, 3)):
            tr = rc.Transition(pid=1, ut=0.0, from_body="Mun", to_body="",
                               from_segment_index=lo, to_segment_index=hi)
            self.assertEqual([], rc.transition_boundaries(tr, ()),
                             "%s -> %s must name no boundary" % (lo, hi))

    def test_transition_boundaries_falls_back_to_the_observed_pair_when_adjacent(self):
        # A single-boundary span with no PHASE list: the observed endpoints ARE
        # that boundary's two sides, so the wave-1 reading is still the honest
        # one and an `assembler-fallback` chain keeps its evaluation.
        tr = rc.Transition(pid=1, ut=0.0, from_body="Kerbin", to_body="Mun",
                           from_segment_index=1, to_segment_index=2)
        crossings = rc.transition_boundaries(tr, ())
        self.assertEqual(1, len(crossings))
        self.assertEqual(2, crossings[0].boundary_index)
        self.assertFalse(crossings[0].unresolved)
        self.assertTrue(crossings[0].body_changed)

    def test_rc_seam_is_unevaluable_not_passing_when_tracing_was_off(self):
        text = variant(("mapRenderTracingOn = True", "mapRenderTracingOn = False"))
        # Drop both measurement records, as a manifest-only lane produces.
        for node in ("SEAM_TANGENT", "SEAM_ENDPOINT"):
            start = text.index("\t\t%s\n" % node)
            end = text.index("\t\t}\n", start) + len("\t\t}\n")
            text = text[:start] + text[end:]
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_SEAM))
        self.assertIn(rc.UNEVAL_SEAM_TRACING_OFF, unevaluable)
        self.assertGreaterEqual(unevaluable[rc.UNEVAL_SEAM_TRACING_OFF], 2)

    def test_rc_seam_does_not_count_a_ship_with_no_body_change_ahead(self):
        def endpoint(reason):
            text = variant(("\t\t\tsampled = True\n\t\t\tratio = 1.002\n",
                            "\t\t\tsampled = False\n\t\t\tskipReason = %s\n" % reason))
            _s, (findings, unevaluable, _m) = rules_for(text)
            self.assertEqual([], fails(findings, rc.RULE_SEAM))
            return unevaluable.get(rc.UNEVAL_SEAM_SKIPPED, 0)
        self.assertEqual(0, endpoint(rc.SEAM_SKIP_NO_BODY_CHANGE))
        self.assertEqual(1, endpoint("next-recording-no-orbit"))

    def test_rc_route_reds_on_a_dock_clip_violation(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("recordedDockUT = 800.0", "recordedDockUT = 600.0")))
        route = fails(findings, rc.RULE_ROUTE)
        self.assertEqual(1, len(route))
        self.assertIn("dock clip", route[0].message)

    def test_rc_const_reds_on_a_drifted_constant(self):
        text = fill(POSITIVE_MANIFEST, overrides={
            "SeamEndpointOracle.DefaultRatioTolerance": 1.05})
        findings, _u, _m = rc.evaluate_rules(rc.parse_render_manifest(text), None)
        const = fails(findings, rc.RULE_CONST)
        self.assertEqual(1, len(const))
        self.assertIn("drifted from the ratified", const[0].message)

    def test_rc_const_reds_on_a_missing_constant(self):
        text = fill(POSITIVE_MANIFEST,
                    drop=("ShadowRenderDriver.SeedFreshnessFrames",))
        findings, _u, _m = rc.evaluate_rules(rc.parse_render_manifest(text), None)
        const = fails(findings, rc.RULE_CONST)
        self.assertEqual(1, len(const))
        self.assertIn("absent from the exported CONSTANTS node", const[0].message)

    def test_rc_const_reds_when_the_alias_diverges_from_its_canonical(self):
        text = fill(POSITIVE_MANIFEST, overrides={
            "CrossMemberSeamStitcher.TangentToleranceRadians": 0.2,
            "PhaseSeamClassifier.DefaultTangentToleranceRadians": 0.2})
        findings, _u, _m = rc.evaluate_rules(rc.parse_render_manifest(text), None)
        # Both drifted from the table AND the alias pair still agrees, so this is
        # two table drifts and no alias finding.
        self.assertEqual(2, len(fails(findings, rc.RULE_CONST)))
        text = fill(POSITIVE_MANIFEST, overrides={
            "CrossMemberSeamStitcher.TangentToleranceRadians": 0.2})
        findings, _u, _m = rc.evaluate_rules(rc.parse_render_manifest(text), None)
        msgs = [f.message for f in fails(findings, rc.RULE_CONST)]
        self.assertTrue(any("alias" in m for m in msgs), msgs)

    def test_rc_const_warns_on_an_unpinned_exported_constant(self):
        text = fill(POSITIVE_MANIFEST).replace(
            "\tPLAN\n", "", 0)
        text = fill(POSITIVE_MANIFEST).replace(
            "\t\tShadowRenderDriver.SeedFreshnessFrames = 2.0",
            "\t\tShadowRenderDriver.SeedFreshnessFrames = 2.0\n"
            "\t\tSomeNewThing.NobodyPinned = 7.5", 1)
        findings, _u, _m = rc.evaluate_rules(rc.parse_render_manifest(text), None)
        warns = [f for f in findings
                 if f.level == rc.LEVEL_WARN and f.rule_id == rc.RULE_CONST]
        self.assertEqual(1, len(warns))
        self.assertIn("not pinned by RATIFIED_TOLERANCES", warns[0].message)

    def test_rc_unknown_reds_on_an_unknown_clock_event_kind(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("kind = reaim-window", "kind = mystery-event")))
        unknown = fails(findings, rc.RULE_UNKNOWN)
        self.assertEqual(1, len(unknown))
        self.assertIn("unknown clock-event kind", unknown[0].message)

    def test_rc_unknown_reds_on_an_unmodelled_observed_record(self):
        _s, (findings, _u, _m) = rules_for(
            variant((ANCHOR_OBSERVED_END, UNKNOWN_OBSERVED_RECORD)))
        unknown = fails(findings, rc.RULE_UNKNOWN)
        self.assertEqual(1, len(unknown))
        self.assertIn("MYSTERY_RECORD", unknown[0].target)

    def test_a_truncated_section_is_unevaluable_never_unknown(self):
        _s, (findings, unevaluable, _m) = rules_for(
            variant((ANCHOR_OBSERVED_END, TRUNCATED_DWELL_RECORD)))
        self.assertEqual([], fails(findings, rc.RULE_UNKNOWN))
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(17, unevaluable["truncated-section-dwell"])

    def test_a_decimated_section_is_counted_apart_from_a_truncated_one(self):
        # Free-play volume (fix 3). The writer THINS SEAM_ENDPOINT above half the
        # per-pid cap instead of running into the cap and going silent, and marks
        # the thinned drops with their own kind. Both are drops and both are
        # counted - but a reader must be able to tell a section that still spans
        # the session at a coarser rate from one that stopped partway through.
        _s, (findings, unevaluable, metrics) = rules_for(
            variant((ANCHOR_OBSERVED_END,
                     truncated_record("SEAM_ENDPOINT", pid=5001,
                                      kind="seam-endpoint-decimated", dropped=2100))))
        self.assertEqual([], fails(findings, rc.RULE_UNKNOWN))
        self.assertEqual(2100, unevaluable["decimated-section-seam_endpoint"])
        self.assertNotIn("truncated-section-seam_endpoint", unevaluable)
        self.assertEqual({"SEAM_ENDPOINT": 2100},
                         metrics["decimatedDropsBySection"])
        # RC-QUAL reports the thinning as a trend row, never as a finding level
        # that could gate.
        quals = [f for f in findings if f.rule_id == rc.RULE_QUAL
                 and f.target == "decimation.SEAM_ENDPOINT"]
        self.assertEqual(1, len(quals))
        self.assertEqual(rc.LEVEL_INFO, quals[0].level)
        self.assertIn("thinned rather than cut off", quals[0].message)

    def test_a_capped_seam_section_still_reads_as_truncated(self):
        # The control: the SAME section, dropped by the CAP rather than thinned,
        # keeps the truncated reason and raises no decimation row. Without this
        # the cell above would pass on a rule that simply renamed every drop.
        _s, (findings, unevaluable, metrics) = rules_for(
            variant((ANCHOR_OBSERVED_END,
                     truncated_record("SEAM_ENDPOINT", pid=5001,
                                      kind="seam-endpoint", dropped=2100))))
        self.assertEqual(2100, unevaluable["truncated-section-seam_endpoint"])
        self.assertNotIn("decimated-section-seam_endpoint", unevaluable)
        self.assertEqual({}, metrics["decimatedDropsBySection"])
        self.assertEqual([], [f for f in findings if f.rule_id == rc.RULE_QUAL
                              and f.target.startswith("decimation.")])

    def test_the_decimated_section_reaches_the_reported_facets(self):
        snap = build(variant((ANCHOR_OBSERVED_END,
                              truncated_record("SEAM_ENDPOINT", pid=5001,
                                               kind="seam-endpoint-decimated",
                                               dropped=2100))))
        facets = rc.observed_composition_facets(snap)[rc.RENDER_COMPOSITION_BLOCK]
        self.assertEqual({"SEAM_ENDPOINT": 2100}, facets["decimatedSections"])
        # A section can be BOTH thinned and later capped, so the two lists are
        # reported separately rather than one being derived from the other.
        self.assertIn("SEAM_ENDPOINT", facets["truncatedSections"])

    def test_the_decimated_kind_vocabulary_matches_the_c_sharp_writer(self):
        # The kind token is the discriminator, so a writer-side rename must red
        # HERE rather than silently degrading every thinned section back into a
        # cliff. Pinned against the shipped C# constant's spelling.
        self.assertEqual(("seam-endpoint-decimated",), rc.TRUNCATED_DECIMATED_KINDS)
        self.assertTrue(rc.truncation_is_decimation("seam-endpoint-decimated"))
        self.assertFalse(rc.truncation_is_decimation("seam-endpoint"))
        self.assertFalse(rc.truncation_is_decimation(""))

    def test_rc_own_reds_on_two_concurrent_treatments_for_one_pid(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("openUT = 14000.0", "openUT = 11000.0")))
        own = fails(findings, rc.RULE_OWN)
        self.assertTrue(own)
        self.assertIn("exactly one treatment is active", own[0].message)

    @staticmethod
    def _with_extra_ownership(rec_id, appear_ut, disappear_ut):
        """The positive fixture plus ONE extra ownership span, APPENDED.

        Appending rather than retiming an existing span is what keeps these cells
        about the publish->draw direction alone: moving a publish away from its
        draw necessarily strands that draw and reds the MIRROR direction too, so
        the resulting finding set no longer isolates the clause under test."""
        return variant((ANCHOR_LAST_OWNERSHIP,
                        ANCHOR_LAST_OWNERSHIP
                        + "\n\t\t}\n\t\tOWNERSHIP_CHANGE\n\t\t{"
                        + "\n\t\t\trecId = %s\n\t\t\tut = %r\n\t\t\tevent = appear"
                          % (rec_id, appear_ut)
                        + "\n\t\t}\n\t\tOWNERSHIP_CHANGE\n\t\t{"
                        + "\n\t\t\trecId = %s\n\t\t\tut = %r\n\t\t\tevent = disappear"
                          % (rec_id, disappear_ut)))

    # --- deviation #5 calibration data: the two s15 free-play WARN shapes ----
    #
    # The FIRST free-play ground-truth manifest (.scout/s15-duna-manifest.txt, a
    # Kerbin->Duna re-aim loop the operator visually validated as correct) raised
    # exactly two publish-without-draw WARNs. Read out of the record, BOTH turned
    # out to be the SAME population, and it is not "a publish with no draw":
    #
    #   recId 61e9177193444e329247d0e8288cf91e (transfer member, pid 3445082362,
    #     18 dwells) - publish [5329053994.561617, 5329053997.561617], and that
    #     recording's FIRST dwell opens at 5329053998.061617. Gap: 0.5 s, under
    #     that dwell's own 2.5 s maxUtStep. Its other EIGHT publishes all
    #     intersect a dwell and raise nothing.
    #   recId 6561c8eb97dd48d6825e9d6c7c04d22a (member 27, pid 650833675, ONE
    #     dwell, still open at export) - publish [5329057525.398653,
    #     5329057531.898653], and its only dwell opens at 5329057532.898653.
    #     Gap: 1.0 s.
    #
    # So the shape is a RENDER-ENTRY LEAD-IN: ownership is published on the frame
    # the Director actually draws, while the DWELL record for that ghost opens on
    # a later classification frame, leaving a sub-frame publish window ahead of
    # the recording's first dwell. Neither exemption can see it - (a) wants NO
    # dwell anywhere and both recIds have dwells; (b) wants a CONCURRENT
    # StockConic dwell and the dwell starts just after the window closes.
    #
    # These cells are CALIBRATION DATA, not a rule change: they pin that both
    # shapes still land on WARN, so a later pass that ratifies a lead-in
    # exemption (or promotes the rest of deviation #5 to FAIL) has to move them
    # deliberately instead of discovering the population again from a live run.

    def test_s15_shape_a_publish_just_ahead_of_a_recordings_first_dwell(self):
        # recB1's first dwell opens at 21000 and its dwells are all StockConic -
        # structurally the 61e91 shape, at fixture scale. The publish closes 1 s
        # earlier, which is inside the 8 s maxUtStep those dwells carry.
        _s, (findings, _u, metrics) = rules_for(
            self._with_extra_ownership("recB1", 20997.0, 20999.0))
        self.assertEqual([], fails(findings, rc.RULE_OWN))
        warns = [f for f in findings
                 if f.level == rc.LEVEL_WARN and f.rule_id == rc.RULE_OWN
                 and "implies a draw" in f.message]
        self.assertEqual(1, len(warns))
        self.assertIn("recB1", warns[0].target)
        self.assertEqual(1, metrics["ownPublishWithoutDraw"])
        self.assertEqual(0, metrics["ownPublishExemptStockConic"])
        self.assertEqual(0, metrics["ownPublishExemptProtoless"])

    def test_s15_shape_b_publish_ahead_of_a_single_dwell_open_at_export(self):
        # The 6561c8 shape: a recording whose ONLY dwell is StockConic and still
        # open when the scene exited, published 1 s before that dwell opens. An
        # open dwell is deliberately part of the shape - the s15 export reason was
        # scene-exit, and open dwells are the population a verb export never sees.
        text = variant(
            (ANCHOR_LAST_OWNERSHIP,
             ANCHOR_LAST_OWNERSHIP
             + "\n\t\t}\n\t\tOWNERSHIP_CHANGE\n\t\t{"
             + "\n\t\t\trecId = recS15\n\t\t\tut = 23200.0\n\t\t\tevent = appear"
             + "\n\t\t}\n\t\tOWNERSHIP_CHANGE\n\t\t{"
             + "\n\t\t\trecId = recS15\n\t\t\tut = 23202.0\n\t\t\tevent = disappear"),
            (ANCHOR_OBSERVED_END, S15_LEAD_IN_OPEN_DWELL))
        _s, (findings, _u, metrics) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_OWN))
        warns = [f for f in findings
                 if f.level == rc.LEVEL_WARN and f.rule_id == rc.RULE_OWN
                 and "implies a draw" in f.message]
        self.assertEqual(1, len(warns))
        self.assertIn("recS15", warns[0].target)
        self.assertEqual(1, metrics["ownPublishWithoutDraw"])
        # NOT the proto-less exemption: the recording DOES have a dwell. Pinning
        # this is what stops a future "just exempt recordings with one dwell"
        # from being mistaken for the lead-in fix.
        self.assertEqual(0, metrics["ownPublishExemptProtoless"])

    def test_the_same_publish_one_second_later_is_the_ratified_stockconic_draw(self):
        # The control that makes the two cells above about the LEAD-IN and
        # nothing else: slide the identical publish forward so it touches the
        # dwell, and exemption (b) claims it. The population is separated by a
        # sub-frame offset, which is exactly why it is calibration data rather
        # than a defect.
        _s, (findings, _u, metrics) = rules_for(
            self._with_extra_ownership("recB1", 20997.0, 21000.0))
        self.assertEqual([], fails(findings, rc.RULE_OWN))
        self.assertEqual([], [f for f in findings
                              if f.rule_id == rc.RULE_OWN
                              and "implies a draw" in f.message])
        self.assertEqual(0, metrics["ownPublishWithoutDraw"])
        self.assertEqual(1, metrics["ownPublishExemptStockConic"])

    def test_rc_own_warns_when_a_published_ownership_has_no_draw(self):
        # An extra recA0 publish over [30000, 32000], where recA0 has no dwell of
        # any treatment. recA0 HAS dwells, so neither ratified exemption applies.
        # The publish->draw direction is capped at WARN pending live calibration
        # (design deviation #5) - still REPORTED and COUNTED, never dropped.
        _s, (findings, _u, metrics) = rules_for(
            self._with_extra_ownership("recA0", 30000.0, 32000.0))
        self.assertEqual([], fails(findings, rc.RULE_OWN))
        warns = [f for f in findings
                 if f.level == rc.LEVEL_WARN and f.rule_id == rc.RULE_OWN
                 and "implies a draw" in f.message]
        self.assertEqual(1, len(warns))
        self.assertIn("recA0", warns[0].target)
        self.assertEqual(1, metrics["ownPublishWithoutDraw"])

    def test_rc_own_exempts_a_publish_for_a_recording_with_no_dwells_at_all(self):
        # The PROTO-LESS pid-0 population: the polyline Driver walk is its only
        # renderer and the Director never opens a dwell for it. Wave-1 keyed this
        # exemption on pid-0 DWELLS, which by construction never exist, so the
        # exemption was dead code and the population would have red'd.
        _s, (findings, _u, metrics) = rules_for(
            self._with_extra_ownership("recProtoless", 30000.0, 32000.0))
        self.assertEqual([], fails(findings, rc.RULE_OWN))
        self.assertEqual([], [f for f in findings
                              if f.rule_id == rc.RULE_OWN
                              and "implies a draw" in f.message])
        self.assertEqual(1, metrics["ownPublishExemptProtoless"])
        self.assertEqual(0, metrics["ownPublishWithoutDraw"])

    def test_rc_own_exempts_a_publish_whose_concurrent_dwell_is_stockconic(self):
        # The Driver-direct bridge / forward-leg population: the polyline draw
        # host is ratified, so the draw is real even though the dwell is not a
        # TracedPath one. recB1's only dwells are StockConic, and this publish
        # spans one of them.
        _s, (findings, _u, metrics) = rules_for(
            self._with_extra_ownership("recB1", 21000.0, 22000.0))
        self.assertEqual([], fails(findings, rc.RULE_OWN))
        self.assertEqual(0, metrics["ownPublishWithoutDraw"])
        self.assertEqual(1, metrics["ownPublishExemptStockConic"])

    def test_rc_own_still_reds_a_draw_with_no_publish(self):
        # The MIRROR direction keeps FAIL. `drewNonOrbitalLegRecordings` is the
        # sole ownership source and publishes on an ACTUAL draw, so a visible
        # TracedPath dwell outside every published interval is a real
        # conservation defect - dropping BOTH directions to WARN would leave the
        # rule unable to red on anything.
        _s, (findings, _u, _m) = rules_for(
            variant(("\t\t\topenUT = 10000.0\n\t\t\tcloseUT = 12000.0",
                     "\t\t\topenUT = 40000.0\n\t\t\tcloseUT = 42000.0")))
        own = fails(findings, rc.RULE_OWN)
        self.assertTrue(own)
        self.assertTrue(any("falls outside every published ownership interval"
                            in f.message for f in own))

    @staticmethod
    def _without_any_ownership():
        """The positive fixture with EVERY OWNERSHIP_CHANGE record deleted.

        Sliced rather than substituted because the point of the cell is the
        GLOBAL absence: a per-record mutation would still leave the manifest
        proving the publish surface ran."""
        text = POSITIVE_MANIFEST
        start = text.index("\t\tOWNERSHIP_CHANGE")
        end = text.index(ANCHOR_OBSERVED_END)
        if not 0 < start < end:
            raise AssertionError("ownership run not located in POSITIVE_MANIFEST")
        stripped = text[:start] + text[end:]
        if "OWNERSHIP_CHANGE" in stripped:
            raise AssertionError("ownership records are not contiguous any more")
        return stripped

    def test_rc_own_declines_the_draw_direction_when_nothing_ever_published(self):
        # V6M `2026-08-25_2056`, read out of the manifest and the source: the
        # DWELL half (ShadowRenderDriver.RunFrame, off ParsekFlight's update) runs
        # map-open or not, while the OWNERSHIP half is published at the end of the
        # polyline Driver's LateUpdate walk, whose second statement is
        # `if (!MapView.MapIsEnabled) return;`. No seam verb opens the map, so the
        # lane produced three visible TracedPath dwells and zero publishes. That is
        # a premise the run never established, not three legs that failed to draw:
        # counted under a named reason, never red.
        _s, (findings, unevaluable, _m) = rules_for(self._without_any_ownership())
        self.assertEqual([], fails(findings, rc.RULE_OWN),
                         [f.as_text() for f in findings])
        self.assertEqual(
            2, unevaluable.get(rc.UNEVAL_OWN_PUBLISH_SURFACE_SILENT),
            dict(unevaluable))

    def test_rc_own_still_reds_a_draw_with_no_publish_once_anything_published(self):
        # THE DISCRIMINATOR IS GLOBAL, AND THIS IS THE HALF THAT KEEPS IT HONEST.
        # One publish anywhere proves the walk ran past the map gate, so a
        # recording whose visible TracedPath dwell has NO ownership record of its
        # own is the leg-that-never-draws defect and keeps FAIL. The publish here
        # names the proto-less population (exemption (a)), so the OTHER direction
        # stays silent and the cell isolates this clause.
        text = self._without_any_ownership().replace(
            ANCHOR_OBSERVED_END,
            "\t\tOWNERSHIP_CHANGE\n\t\t{\n\t\t\trecId = recProtoless"
            "\n\t\t\tut = 30000.0\n\t\t\tevent = appear\n\t\t}"
            "\n\t\tOWNERSHIP_CHANGE\n\t\t{\n\t\t\trecId = recProtoless"
            "\n\t\t\tut = 32000.0\n\t\t\tevent = disappear\n\t\t}\n"
            + ANCHOR_OBSERVED_END, 1)
        _s, (findings, unevaluable, _m) = rules_for(text)
        own = fails(findings, rc.RULE_OWN)
        self.assertEqual(2, len(own), [f.as_text() for f in findings])
        self.assertTrue(all("NO ownership record" in f.message for f in own))
        self.assertNotIn(rc.UNEVAL_OWN_PUBLISH_SURFACE_SILENT, unevaluable)

    def test_rc_own_names_the_enclosing_dwell_of_an_overlap(self):
        # The running furthest-close sweep reports the dwell that is ACTUALLY
        # overlapped rather than whichever one happened to be adjacent in the
        # open-UT order. pid 5001's stretched dwell [10000, 19000] encloses
        # [14000, 16000], and the finding must name the long one.
        _s, (findings, _u, _m) = rules_for(
            variant(("\t\t\topenUT = 10000.0\n\t\t\tcloseUT = 12000.0",
                     "\t\t\topenUT = 10000.0\n\t\t\tcloseUT = 19000.0")))
        own = [f for f in fails(findings, rc.RULE_OWN)
               if "exactly one treatment is active" in f.message]
        self.assertEqual(1, len(own))
        self.assertIn("[10000.0, 19000.0]", own[0].message)

    def test_rc_descent_catches_a_non_adjacent_concurrent_member(self):
        # THE SHAPE A CONSECUTIVE-PAIR WALK MISSES. Sorted by open UT the descent
        # dwells run: member 0 [10000, 19000], member 0 [14000, 16000], member 1
        # [16000, 18000]. The first pair is same-member (skipped by contract) and
        # the second pair does not overlap, so a pairwise walk sees nothing -
        # while member 0's long dwell plainly overlaps member 1's. Only a running
        # furthest-close per member catches it.
        _s, (findings, _u, _m) = rules_for(variant(
            ("descentMemberIndices = 1", "descentMemberIndices = 0,1"),
            ("\t\t\topenUT = 10000.0\n\t\t\tcloseUT = 12000.0",
             "\t\t\topenUT = 10000.0\n\t\t\tcloseUT = 19000.0"),
            ("\t\t\topenUT = 12000.0\n\t\t\tcloseUT = 14000.0",
             "\t\t\topenUT = 16500.0\n\t\t\tcloseUT = 17000.0")))
        descent = [f for f in fails(findings, rc.RULE_DESCENT)
                   if "render concurrently" in f.message]
        # BOTH member-1 dwells fall inside member 0's long one, and a pairwise
        # walk sees NEITHER: its only cross-member comparison is
        # (member 0 [14000, 16000], member 1 [16000, 18000]), which does not
        # overlap on the strict test.
        self.assertEqual(2, len(descent))
        self.assertTrue(all("member 0 [10000.0, 19000.0] overlaps" in f.message
                            for f in descent))


class OracleIndependenceTests(unittest.TestCase):
    """Both legs of the design's binding independence rule."""

    def test_leg_1_plan_primitive_drifted_from_the_stock_table(self):
        # 21560 is 4.9e-4 relative from Kerbin's ratified 21549.425183089825 -
        # inside the near-match band, so it is a DRIFTED primitive rather than an
        # unlisted body, and the finding names leg 1 explicitly.
        _s, (findings, _u, _m) = rules_for(variant((
            "launchBodyRotationPeriodSeconds = 21549.425183089825",
            "launchBodyRotationPeriodSeconds = 21560.0")))
        const = fails(findings, rc.RULE_CONST)
        self.assertEqual(1, len(const))
        self.assertIn("leg 1 (solver drift)", const[0].message)
        self.assertIn("Kerbin", const[0].message)

    def test_leg_1_stays_silent_for_a_body_the_table_does_not_carry(self):
        # Far outside the near-match band => an unlisted or modded body, which is
        # DEFINED-UNEVALUABLE. A red here would be the verifier asserting that
        # only five bodies exist.
        _s, (findings, unevaluable, _m) = rules_for(variant((
            "launchBodyRotationPeriodSeconds = 21549.425183089825",
            "launchBodyRotationPeriodSeconds = 47000.0")))
        self.assertEqual([], fails(findings, rc.RULE_CONST))
        self.assertEqual(2, unevaluable[rc.UNEVAL_PRIMITIVE_BODY_UNKNOWN])

    def test_leg_1_uses_the_exact_row_when_a_body_name_is_present(self):
        # The forward-compatible launchBodyName key (absent from schema v1): with
        # a name the check is exact against THAT row, not "some known period".
        text = variant(("\t\t\tlaunchHoldEngaged = True",
                        "\t\t\tlaunchBodyName = Mun\n\t\t\tlaunchHoldEngaged = True"))
        _s, (findings, _u, _m) = rules_for(text)
        const = fails(findings, rc.RULE_CONST)
        self.assertEqual(1, len(const))
        self.assertIn("for body 'Mun'", const[0].message)

    def test_leg_2_observed_trigger_drifted_from_the_recomputation(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("detailA = 10700.0", "detailA = 10750.0")))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent))
        self.assertIn("leg 2 (render drift)", descent[0].message)
        self.assertIn("triggerUT", descent[0].message)

    def test_leg_2_observed_residual_drifted_from_zero(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("detailC = 0.0\n\t\t\tdetailS = Descent\n\t\t\tdetailD = 1700.0"
                     "\n\t\t}\n\t\tCLOCK_EVENT"
                     "\n\t\t{\n\t\t\tkind = descent-phase\n\t\t\townerIndex = 1\n"
                     "\t\t\tcycleIndex = 1",
                     "detailC = 0.5\n\t\t\tdetailS = Descent\n\t\t\tdetailD = 1700.0"
                     "\n\t\t}\n\t\tCLOCK_EVENT"
                     "\n\t\t{\n\t\t\tkind = descent-phase\n\t\t\townerIndex = 1\n"
                     "\t\t\tcycleIndex = 1")))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent))
        self.assertIn("site rotation residual", descent[0].message)

    def test_the_two_legs_are_distinguishable_in_the_message(self):
        # The design requires the finding to NAME which leg disagreed; a single
        # "mismatch" string would leave a solver bug and a render bug identical.
        _s, (leg1, _u, _m) = rules_for(variant((
            "launchBodyRotationPeriodSeconds = 21549.425183089825",
            "launchBodyRotationPeriodSeconds = 21560.0")))
        _s, (leg2, _u, _m) = rules_for(
            variant(("detailA = 10700.0", "detailA = 10750.0")))
        self.assertTrue(all("leg 1" in f.message for f in fails(leg1)))
        self.assertTrue(all("leg 2" in f.message for f in fails(leg2)))


# The cycle-1 descent event of POSITIVE_MANIFEST, as the anchor the per-window
# capture shift cells rewrite.
CYCLE1_DESCENT_ANCHOR = ("\t\t\tcycleIndex = 1\n\t\t\tut = 16700.0\n"
                         "\t\t\tdetailA = 16700.0\n\t\t\tdetailB = 14400.0\n"
                         "\t\t\tdetailC = 0.0\n\t\t\tdetailS = Descent\n"
                         "\t\t\tdetailD = 1700.0\n")


class DescentWindowCaptureShiftTests(unittest.TestCase):
    """RC-DESCENT leg 2 on a heliocentric parking-path unit (W1 landings A3): the
    trigger of each window is timed off that window's APPLIED capture shift, which
    the writer stamps on the event as ``detailE``. The plan unit's
    ``captureShiftSeconds`` is the builder's one geometric estimate, so a recompute
    from it alone reds a correct render."""

    WINDOW_SHIFT = -1000.0

    def _window_timing(self):
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        unit = [u for u in snap.units if 1 in u.descent_member_indices][0]
        self.assertEqual(0.0, unit.capture_shift_seconds)
        _c, entry, trigger = rc.compute_descent_timing(
            1, unit.phase_anchor_ut, unit.cadence_seconds, unit.span_start_ut,
            unit.recorded_deorbit_ut, unit.destination_body_rotation_period_seconds,
            self.WINDOW_SHIFT, unit.loiter_cuts)
        # The window shift must move BOTH instants, or the cells below prove nothing.
        self.assertNotAlmostEqual(16700.0, trigger)
        self.assertNotAlmostEqual(14400.0, entry)
        return entry, trigger

    def _event(self, entry, trigger, detail_e=None, detail_f=None, detail_g=None):
        tail = "" if detail_e is None else "\t\t\tdetailE = %r\n" % detail_e
        tail += "" if detail_f is None else "\t\t\tdetailF = %r\n" % detail_f
        tail += "" if detail_g is None else "\t\t\tdetailG = %r\n" % detail_g
        return ("\t\t\tcycleIndex = 1\n\t\t\tut = %r\n\t\t\tdetailA = %r\n"
                "\t\t\tdetailB = %r\n\t\t\tdetailC = 0.0\n\t\t\tdetailS = Descent\n"
                "\t\t\tdetailD = 1700.0\n%s" % (trigger, trigger, entry, tail))

    def test_a_build_shift_only_recompute_reds_the_window_timed_event(self):
        entry, trigger = self._window_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR, self._event(entry, trigger))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(2, len(descent), [f.message for f in descent])
        self.assertTrue(all("leg 2 (render drift)" in f.message for f in descent))
        self.assertTrue(any("triggerUT" in f.message for f in descent))
        self.assertTrue(any("entryUT" in f.message for f in descent))

    def test_the_events_own_shift_makes_the_same_event_pass(self):
        entry, trigger = self._window_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR, self._event(entry, trigger, self.WINDOW_SHIFT))))
        self.assertEqual([], fails(findings, rc.RULE_DESCENT))

    def test_the_events_shift_still_reds_a_real_drift(self):
        entry, trigger = self._window_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(entry, trigger + 50.0, self.WINDOW_SHIFT))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent))
        self.assertIn("triggerUT", descent[0].message)

    def test_a_faithful_window_stamps_zero_and_is_read_as_zero(self):
        # A window that falls back faithful applies shift 0 on a unit whose build
        # shift is not 0: the event's 0.0 must be USED, not treated as absent.
        text = variant(("captureShiftSeconds = 0.0", "captureShiftSeconds = -1000.0"),
                       (CYCLE1_DESCENT_ANCHOR, self._event(14400.0, 16700.0, 0.0)))
        _s, (findings, _u, _m) = rules_for(text)
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual([], [f for f in descent if "cycle=1" in f.target])
        # The cycle-0 event carries no detailE, so it is recomputed from the plan
        # unit's (now -1000 s) build shift and reds: the fallback is the plan value.
        self.assertTrue([f for f in descent if "cycle=0" in f.target])

    def test_detail_e_parses_and_is_nan_when_absent(self):
        snap = rc.parse_render_manifest(fill(variant(
            (CYCLE1_DESCENT_ANCHOR, self._event(14400.0, 16700.0, -1234.5)))))
        descent = {e.cycle_index: e for e in snap.clock_events
                   if e.kind == "descent-phase"}
        self.assertAlmostEqual(-1234.5, descent[1].detail_e)
        self.assertTrue(math.isnan(descent[0].detail_e))
        for e in snap.clock_events:
            if e.kind != "descent-phase":
                self.assertTrue(math.isnan(e.detail_e), e.kind)

    # The S4 site-align offset (detailF): the window's trigger is that much later than
    # the plan primitives alone give, and the plan does not carry it.
    OFFSET = 140.0  # 16.8 deg of the manifest's 3000 s target rotation

    def _offset_timing(self):
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        unit = [u for u in snap.units if 1 in u.descent_member_indices][0]
        _c, entry, trigger = rc.compute_descent_timing(
            1, unit.phase_anchor_ut, unit.cadence_seconds, unit.span_start_ut,
            unit.recorded_deorbit_ut, unit.destination_body_rotation_period_seconds,
            self.WINDOW_SHIFT, unit.loiter_cuts, site_align_offset=self.OFFSET)
        _c, _e, plain = rc.compute_descent_timing(
            1, unit.phase_anchor_ut, unit.cadence_seconds, unit.span_start_ut,
            unit.recorded_deorbit_ut, unit.destination_body_rotation_period_seconds,
            self.WINDOW_SHIFT, unit.loiter_cuts)
        self.assertAlmostEqual(self.OFFSET, trigger - plain)
        return entry, trigger

    def test_a_turned_window_without_its_offset_reds(self):
        entry, trigger = self._offset_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR, self._event(entry, trigger, self.WINDOW_SHIFT))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent), [f.message for f in descent])
        self.assertIn("triggerUT", descent[0].message)

    def test_the_events_own_offset_makes_the_turned_window_pass(self):
        entry, trigger = self._offset_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(entry, trigger, self.WINDOW_SHIFT, self.OFFSET))))
        self.assertEqual([], fails(findings, rc.RULE_DESCENT))

    def test_the_events_offset_still_reds_a_real_drift(self):
        entry, trigger = self._offset_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(entry, trigger + 50.0, self.WINDOW_SHIFT, self.OFFSET))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent))
        self.assertIn("triggerUT", descent[0].message)

    def test_detail_f_parses_and_is_nan_when_absent(self):
        snap = rc.parse_render_manifest(fill(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(14400.0, 16700.0, -1234.5, 140.25)))))
        descent = {e.cycle_index: e for e in snap.clock_events
                   if e.kind == "descent-phase"}
        self.assertAlmostEqual(140.25, descent[1].detail_f)
        self.assertTrue(math.isnan(descent[0].detail_f))

    # What the window's launch adds to the even step (detailG): a launch from a moon goes
    # when that moon is in place, so the whole window, trigger included, starts later.
    WINDOW_OFFSET = 700.0

    def _moon_window_timing(self):
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        unit = [u for u in snap.units if 1 in u.descent_member_indices][0]
        args = (unit.cadence_seconds, unit.span_start_ut, unit.recorded_deorbit_ut,
                unit.destination_body_rotation_period_seconds,
                unit.capture_shift_seconds, unit.loiter_cuts)
        _c, entry, trigger = rc.compute_descent_timing(
            1, unit.phase_anchor_ut + self.WINDOW_OFFSET, *args)
        _c, even_entry, _t = rc.compute_descent_timing(1, unit.phase_anchor_ut, *args)
        self.assertAlmostEqual(self.WINDOW_OFFSET, entry - even_entry)
        return entry, trigger

    def test_a_moon_window_timed_on_the_even_step_reds(self):
        entry, trigger = self._moon_window_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR, self._event(entry, trigger))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertTrue(any("entryUT" in f.message for f in descent),
                        [f.message for f in descent])

    def test_the_events_own_window_makes_the_moon_window_pass(self):
        entry, trigger = self._moon_window_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(entry, trigger, detail_g=self.WINDOW_OFFSET))))
        self.assertEqual([], fails(findings, rc.RULE_DESCENT))

    def test_the_events_window_still_reds_a_real_drift(self):
        entry, trigger = self._moon_window_timing()
        _s, (findings, _u, _m) = rules_for(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(entry, trigger + 50.0, detail_g=self.WINDOW_OFFSET))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent), [f.message for f in descent])
        self.assertIn("triggerUT", descent[0].message)

    def test_detail_g_parses_and_is_nan_when_absent(self):
        snap = rc.parse_render_manifest(fill(variant(
            (CYCLE1_DESCENT_ANCHOR,
             self._event(14400.0, 16700.0, detail_g=700.25)))))
        descent = {e.cycle_index: e for e in snap.clock_events
                   if e.kind == "descent-phase"}
        self.assertAlmostEqual(700.25, descent[1].detail_g)
        self.assertTrue(math.isnan(descent[0].detail_g))


# ---------------------------------------------------------------------------
# Spec surface: window grammar + the three anti-vacuity notches.
# ---------------------------------------------------------------------------


class SpecSurfaceTests(unittest.TestCase):

    def test_no_block_declared_is_valid(self):
        self.assertEqual([], rc.validate_render_composition_expectations(None))

    def test_a_non_table_block_is_rejected(self):
        errs = rc.validate_render_composition_expectations(7)
        self.assertEqual(1, len(errs))
        self.assertIn("must be a table", errs[0])

    def test_unknown_keys_are_rejected(self):
        errs = rc.validate_render_composition_expectations({"minDwells": 3})
        self.assertTrue(any("unknown key(s)" in e for e in errs))

    def test_bool_is_rejected_as_a_window_despite_being_an_int_subclass(self):
        errs = rc.validate_render_composition_expectations({"dwells": True})
        self.assertEqual(1, len(errs))
        self.assertIn("must be a non-negative int", errs[0])
        errs = rc.validate_render_composition_expectations(
            {"dwells": {"min": True}})
        self.assertTrue(any("must be a non-negative int" in e for e in errs))

    def test_window_grammar_edges(self):
        cases = {
            "negative bare int": ({"dwells": -1}, "must be >= 0"),
            "empty window": ({"dwells": {}}, "gates nothing"),
            "unknown window key": ({"dwells": {"min": 1, "avg": 2}},
                                   "unknown key(s)"),
            "min above max": ({"dwells": {"min": 5, "max": 2}}, "min 5 > max 2"),
            "non-table window": ({"dwells": "many"}, "must be a non-negative int"),
        }
        for label, (block, needle) in cases.items():
            errs = rc.validate_render_composition_expectations(block)
            self.assertTrue(any(needle in e for e in errs), "%s: %r" % (label, errs))

    def test_the_window_grammar_matches_saveparses_semantics(self):
        # The two implementations are deliberate COPIES (saveparse's are
        # privates). This cell is the drift guard between them: same inputs,
        # same verdict, so a change to one that is not made to the other reds.
        samples = [3, 0, -1, True, {"min": 1}, {"max": 0}, {"min": 1, "max": 5},
                   {"min": 5, "max": 1}, {}, {"min": True}, {"avg": 2}, "x", None]
        for val in samples:
            mine = rc._validate_window("p", val)
            theirs = saveparse._validate_window("p", val)
            self.assertEqual(bool(theirs), bool(mine), repr(val))
            self.assertEqual(theirs, mine, repr(val))

    def test_all_five_copied_helpers_match_saveparses_semantics(self):
        # FIVE helpers are copies, not one: the window grammar, the three
        # anti-vacuity notches, and the evaluator's `_check_window`. The cell
        # above covered exactly one of them, so four could drift silently.
        keys = ("dwells", "cycles", "unevaluable")
        blocks = [
            {}, {"gating": True}, {"gating": False}, {"gating": "true"},
            {"gating": 1}, {"gating": True, "dwells": 3},
            {"gating": True, "dwells": {"min": 0}},
            {"gating": True, "dwells": {"min": 0, "max": 4}},
            {"dwells": {"min": 0}},
            {"gating": True, "cycles": {"min": 0}, "unevaluable": {"max": 2}},
        ]
        for block in blocks:
            with self.subTest(block=block):
                self.assertEqual(saveparse._validate_gating("p", block),
                                 rc._validate_gating("p", block))
                self.assertEqual(
                    saveparse._validate_armed_empty("p", block, keys),
                    rc._validate_armed_empty("p", block, keys))
                self.assertEqual(
                    saveparse._validate_armed_unreddable("p", block, keys),
                    rc._validate_armed_unreddable("p", block, keys))
        for spec_val in (3, 0, True, {"min": 1}, {"max": 0},
                         {"min": 1, "max": 5}, {}, "x", None):
            for measured in (0, 1, 5, 9):
                with self.subTest(spec_val=spec_val, measured=measured):
                    mine, theirs = [], []
                    rc._check_window("p", spec_val, measured, mine)
                    saveparse._check_window("p", spec_val, measured, theirs)
                    self.assertEqual(theirs, mine)

    def test_the_gating_key_is_imported_from_saveparse_not_copied(self):
        # It is the spelling of a spec KEY: two modules disagreeing about it
        # would let an armed block read as unarmed on one side.
        self.assertIs(saveparse.GATING_KEY, rc.GATING_KEY)

    def test_gating_must_be_a_bool(self):
        errs = rc.validate_render_composition_expectations(
            {"gating": "true", "dwells": 1})
        self.assertTrue(any("must be a bool" in e for e in errs))

    def test_armed_with_no_assertion_key_is_an_error(self):
        errs = rc.validate_render_composition_expectations({"gating": True})
        self.assertEqual(1, len(errs))
        self.assertIn("gates nothing", errs[0])
        # Unarmed and empty is only a WARNING - a reading that asserts nothing is
        # uninformative, not a lie.
        self.assertEqual([], rc.validate_render_composition_expectations(
            {"gating": False}))
        warns = rc.render_composition_expectation_warnings(
            {"renderComposition": {}})
        self.assertEqual(1, len(warns))
        self.assertIn("gates nothing", warns[0])

    def test_an_armed_min_zero_window_can_never_red_and_is_refused(self):
        errs = rc.validate_render_composition_expectations(
            {"gating": True, "dwells": {"min": 0}})
        self.assertEqual(1, len(errs))
        self.assertIn("can never red", errs[0])
        # With a max beside it the window is a real gate.
        self.assertEqual([], rc.validate_render_composition_expectations(
            {"gating": True, "dwells": {"min": 0, "max": 20}}))
        # UNARMED, the same window is merely a reading.
        self.assertEqual([], rc.validate_render_composition_expectations(
            {"dwells": {"min": 0}}))

    def test_list_keys_reject_empty_unknown_duplicate_and_non_string(self):
        cases = {
            "empty": ({"warpBuckets": []}, "asserts nothing"),
            "unknown": ({"warpBuckets": ["warp10"]}, "unknown value"),
            "duplicate": ({"warpBuckets": ["warp1x", "warp1x"]},
                          "listed more than once"),
            "non string": ({"warpBuckets": [7]}, "must be a string"),
            "not a list": ({"warpBuckets": "warp1x"}, "must be a list"),
            "seam kind": ({"requireSeamKinds": ["wobbly"]}, "unknown value"),
        }
        for label, (block, needle) in cases.items():
            errs = rc.validate_render_composition_expectations(block)
            self.assertTrue(any(needle in e for e in errs), "%s: %r" % (label, errs))
        self.assertEqual([], rc.validate_render_composition_expectations(
            {"warpBuckets": ["warp1x", "warp100"],
             "requireSeamKinds": ["rigid", "flexible-soi"]}))

    def test_require_seam_kinds_only_accepts_kinds_the_writer_can_emit(self):
        # `SeamKindToken` emits exactly three tokens and `switch-continuation` is
        # not one of them - it belongs to PhaseSeamClassifier's PhaseSeamKind,
        # which never reaches a manifest SEAM record. A spec requiring it could
        # only ever fly and red, so it is refused BEFORE launch.
        self.assertEqual(("rigid", "flexible-soi", "none"), rc.SEAM_KINDS)
        self.assertEqual(("rigid", "flexible-soi"), rc.SEAM_KINDS_REQUIRABLE)
        for token in ("switch-continuation", "none"):
            with self.subTest(token=token):
                errs = rc.validate_render_composition_expectations(
                    {"requireSeamKinds": [token]})
                self.assertTrue(any("unknown value" in e for e in errs), errs)

    def test_the_parse_vocabulary_still_tolerates_none(self):
        # `none` is a REAL emitted token: a boundary with no distinguished seam.
        # It must parse without reaching RC-UNKNOWN even though no spec may
        # require it.
        self.assertIn("none", rc.SEAM_KINDS)
        _s, (findings, _u, _m) = rules_for(
            POSITIVE_MANIFEST.replace("kind = rigid", "kind = none", 1))
        self.assertEqual([], [f for f in fails(findings, rc.RULE_UNKNOWN)
                              if "seam kind" in f.message])

    def test_block_accessors(self):
        self.assertEqual((), rc.declared_composition_blocks(None))
        self.assertEqual((), rc.declared_composition_blocks({}))
        self.assertEqual(("renderComposition",), rc.declared_composition_blocks(
            {"renderComposition": {"dwells": 1}}))
        self.assertEqual((), rc.armed_composition_blocks(
            {"renderComposition": {"dwells": 1}}))
        self.assertEqual(("renderComposition",), rc.armed_composition_blocks(
            {"renderComposition": {"gating": True, "dwells": 1}}))
        self.assertFalse(rc.gating_armed({"renderComposition": {"dwells": 1}}))
        self.assertTrue(rc.gating_armed(
            {"renderComposition": {"gating": True, "dwells": 1}}))
        # gating = "true" (a string) is NOT armed; the validator rejects it
        # up front, and the accessor must not treat a truthy string as an arm.
        self.assertFalse(rc.gating_armed(
            {"renderComposition": {"gating": "true", "dwells": 1}}))

    def test_render_composition_is_not_a_reserved_expectation_block(self):
        # SPEC decision 6, and the `ledger` shape: a block enters
        # RESERVED_EXPECTATION_BLOCKS only while NO evaluator owns it. This
        # evaluator ships in the same change, so the name never enters the tuple
        # and evaluate_expectations tolerates it as an unknown block.
        import hlib
        self.assertEqual(("route", "loop"), hlib.RESERVED_EXPECTATION_BLOCKS)
        self.assertNotIn(rc.RENDER_COMPOSITION_BLOCK,
                         hlib.RESERVED_EXPECTATION_BLOCKS)

    def test_the_assertion_key_vocabulary_is_pinned(self):
        self.assertEqual(("gating", "dwells", "cycles", "unevaluable",
                          "ownershipChanges",
                          "warpBuckets", "requireSeamKinds"),
                         rc.RENDER_COMPOSITION_BLOCK_KEYS)
        self.assertEqual(("dwells", "cycles", "unevaluable",
                          "ownershipChanges"),
                         rc.RENDER_COMPOSITION_WINDOW_KEYS)
        self.assertEqual(("warpBuckets", "requireSeamKinds"),
                         rc.RENDER_COMPOSITION_LIST_KEYS)

    def test_the_promoted_key_takes_the_same_grammar_and_notches(self):
        """`ownershipChanges` (todo
        RENDERCOMPOSE-OWNERSHIPCHANGES-IS-NOT-WINDOWABLE) is a RECORDED facet
        promoted to a window key. It is not a second grammar: every notch the
        original three carry applies to it unchanged."""
        for key in ("ownershipChanges",):
            self.assertEqual([], rc.validate_render_composition_expectations(
                {"gating": True, key: {"min": 1}}), key)
            # bare int = exact pin, and a negative one is refused
            self.assertEqual([], rc.validate_render_composition_expectations(
                {key: 0}), key)
            self.assertTrue(any("must be >= 0" in e for e in
                                rc.validate_render_composition_expectations(
                                    {key: -1})), key)
            # bool is not an int here either
            self.assertTrue(any("must be a non-negative int" in e for e in
                                rc.validate_render_composition_expectations(
                                    {key: True})), key)
            # the empty-window notch
            self.assertTrue(any("gates nothing" in e for e in
                                rc.validate_render_composition_expectations(
                                    {key: {}})), key)
            # the ARMED-unreddable notch: `{ min = 0 }` alone can never red
            self.assertTrue(any("can never red" in e for e in
                                rc.validate_render_composition_expectations(
                                    {"gating": True, key: {"min": 0}})), key)
            # ... and unarmed it is merely inert, not an error
            self.assertEqual([], rc.validate_render_composition_expectations(
                {key: {"min": 0}}), key)

    def test_a_key_outside_the_extended_set_is_still_rejected(self):
        """The extension accepts EXACTLY the promoted spelling. Neighbours of
        it - facet names that were NOT promoted, a near-miss of the one that
        was, and the window keys of the retired route overview line - stay
        pre-launch errors."""
        for key in ("lineBranches", "planUnits",
                    "chainBuilds", "transitions", "seamEndpoints",
                    "ownershipChange",
                    "routeLineBuilds", "routeCoDrawViolations"):
            errs = rc.validate_render_composition_expectations({key: {"min": 1}})
            self.assertTrue(any("unknown key(s)" in e for e in errs), key)


# ---------------------------------------------------------------------------
# Facets + the evaluator.
# ---------------------------------------------------------------------------


class FacetTests(unittest.TestCase):

    def test_facets_are_empty_when_nothing_was_measured(self):
        # ABSENT means "not measured", never zero.
        self.assertEqual({}, rc.observed_composition_facets(None))
        self.assertEqual({}, rc.observed_composition_facets(
            rc.parse_render_manifest("")))

    def test_facets_mirror_the_block_layout_and_carry_the_window_keys(self):
        facets = rc.observed_composition_facets(build(POSITIVE_MANIFEST))
        block = facets["renderComposition"]
        for key in rc.RENDER_COMPOSITION_WINDOW_KEYS:
            self.assertIn(key, block)
        self.assertEqual(8, block["dwells"])
        self.assertEqual(4, block["cycles"])       # two per unit, two units
        self.assertEqual(1, block["unevaluable"])
        self.assertEqual({"warp1x": 460, "warpPhys": 0, "warp100": 80,
                          "warp1000": 0, "warpHigh": 0}, block["warpBuckets"])
        self.assertEqual({"rigid": 2, "flexible-soi": 1}, block["seamKinds"])
        self.assertEqual({"cycle-rollover": 6, "descent-phase": 2,
                          "reaim-window": 1, "hold-engage": 1,
                          "hold-release": 1}, block["clockEvents"])
        self.assertEqual({"TracedPath": 2, "StockConic": 6}, block["treatments"])
        self.assertEqual(2, block["planUnits"])
        self.assertEqual([], block["truncatedSections"])

    def test_the_unevaluable_window_counts_lost_per_frame_records_once(self):
        # A flight at 1x on the map drops thousands of seam endpoints. The
        # ledger keeps their number; the window counts what went unanswered.
        block = rc.observed_composition_facets(build(variant(
            (ANCHOR_OBSERVED_END,
             truncated_record("SEAM_ENDPOINT", pid=5001,
                              kind="seam-endpoint-decimated", dropped=6001)
             [:-len(ANCHOR_OBSERVED_END)]
             + truncated_record("SEAM_ENDPOINT", pid=5001,
                                kind="seam-endpoint", dropped=601)))))["renderComposition"]
        self.assertEqual(6001, block["unevaluableReasons"][
            "decimated-section-seam_endpoint"])
        self.assertEqual(601, block["unevaluableReasons"][
            "truncated-section-seam_endpoint"])
        self.assertEqual(3, block["unevaluable"])  # the fixture's own one and two
        self.assertEqual(5, rc.unanswered_count(
            {"seam-endpoint-skipped": 4,
             "truncated-section-seam_endpoint:global": 17,
             "truncated-section-all:global": 0}))

    def test_a_flood_of_lost_change_records_still_breaks_the_unevaluable_window(self):
        # These are written on a change alone: thousands of them are a flicker, and no
        # rule reports it but this window.
        for section in ("LINE_BRANCH", "TRANSITION", "CLOCK_EVENT",
                        "OWNERSHIP_CHANGE:global", "ALL:global", "DWELL"):
            with self.subTest(section=section):
                snap = build(variant((ANCHOR_OBSERVED_END, truncated_record(
                    section, pid=5001, kind="family-cap", dropped=5000))))
                res = rc.evaluate_render_composition(
                    {"renderComposition": {"gating": True, "unevaluable": {"max": 1000}}}, snap)
                self.assertTrue(any("unevaluable 5001" in m for m in res.mismatches),
                                res.mismatches)

    def test_facets_record_the_rule_census_and_the_unevaluable_ledger(self):
        block = rc.observed_composition_facets(
            build(POSITIVE_MANIFEST))["renderComposition"]
        self.assertEqual({}, block["findings"]["FAIL"])
        self.assertEqual({}, block["findings"]["WARN"])
        self.assertEqual({"RC-QUAL": 5}, block["findings"]["INFO"])
        # The ledger names WHY a clause could not be answered. The positive fixture
        # has exactly one such clause left after schema v1.1: its synthetic 3000 s
        # destination rotation belongs to no ratified body.
        self.assertEqual({"plan-primitive-body-unidentified": 1},
                         block["unevaluableReasons"])

    def test_quality_facets_are_json_safe(self):
        import json
        block = rc.observed_composition_facets(
            build(POSITIVE_MANIFEST))["renderComposition"]
        # NaN/Inf ride as None: a run JSON read with strict parsing must not
        # carry a NaN literal, and "not measured" is exactly what None means.
        json.dumps(block, allow_nan=False)
        self.assertAlmostEqual(0.05, block["quality"]["maxTangentAngleRad"])
        self.assertAlmostEqual(1.002, block["quality"]["maxEndpointRatio"])
        self.assertIsNone(block["quality"]["maxInteriorGapSeconds"])
        self.assertEqual([2.0], block["quality"]["cutWholeRatios"])
        self.assertEqual(0, block["quality"]["coverUnexplainedGaps"])


class EvaluateTests(unittest.TestCase):

    POS = {"renderComposition": {"dwells": {"min": 4},
                                 "cycles": {"min": 2},
                                 "unevaluable": {"max": 10}}}

    def test_no_block_declared_is_an_empty_report_row_with_facets(self):
        res = rc.evaluate_render_composition({}, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_REPORT, res.status)
        self.assertFalse(res.gating)
        self.assertEqual((), res.blocks)
        self.assertEqual((), res.mismatches)
        self.assertTrue(res.observed)          # facets are UNCONDITIONAL
        self.assertIs(True, res.parsed)

    def test_an_absent_manifest_is_a_defined_mismatch_on_every_declared_block(self):
        res = rc.evaluate_render_composition(self.POS, None)
        self.assertEqual(("renderComposition",), res.blocks)
        self.assertEqual(1, len(res.mismatches))
        self.assertIn("manifest absent", res.mismatches[0])
        self.assertIsNone(res.parsed)
        self.assertEqual({}, res.observed)
        # Unarmed, the fault is RECORDED and moves no verdict.
        self.assertEqual(rc.STATUS_REPORT, res.status)

    def test_an_absent_manifest_reds_an_armed_block(self):
        exp = {"renderComposition": dict(self.POS["renderComposition"],
                                         gating=True)}
        res = rc.evaluate_render_composition(exp, None)
        self.assertEqual(rc.STATUS_FAIL, res.status)
        self.assertTrue(res.gating)
        self.assertEqual(res.mismatches, res.armed_mismatches)

    def test_an_unparseable_manifest_is_a_defined_mismatch_not_zero_records(self):
        res = rc.evaluate_render_composition(
            self.POS, rc.parse_render_manifest("GAME\n{\n}\n"))
        self.assertEqual(1, len(res.mismatches))
        self.assertIn("manifest unreadable", res.mismatches[0])
        self.assertIn("RENDER_MANIFEST", res.mismatches[0])
        self.assertIs(False, res.parsed)

    def test_a_clean_armed_run_passes(self):
        exp = {"renderComposition": dict(self.POS["renderComposition"],
                                         gating=True)}
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_PASS, res.status, res.mismatches)
        self.assertEqual((), res.armed_mismatches)
        self.assertEqual((), res.fail_findings)
        self.assertEqual(5, len(res.findings))     # the RC-QUAL trend rows

    def test_an_armed_window_miss_reds(self):
        exp = {"renderComposition": {"gating": True, "dwells": {"min": 99}}}
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_FAIL, res.status)
        self.assertEqual(("renderComposition.dwells 8 < min 99",), res.mismatches)

    # -- the promoted window key ---------------------------------------------
    #
    # The positive fixture measures ownershipChanges 4. The key gets a min
    # violation, a max violation and an in-window pass off THAT number, so the
    # cells test the gate rather than a fixture that could never satisfy it.

    PROMOTED = {"ownershipChanges": 4}

    def test_each_promoted_key_reds_below_its_floor(self):
        for key, measured in self.PROMOTED.items():
            exp = {"renderComposition": {"gating": True,
                                         key: {"min": measured + 5}}}
            res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
            self.assertEqual(rc.STATUS_FAIL, res.status, key)
            self.assertEqual(("renderComposition.%s %d < min %d"
                              % (key, measured, measured + 5),),
                             res.mismatches, key)

    def test_each_promoted_key_reds_above_its_ceiling(self):
        for key, measured in self.PROMOTED.items():
            if measured == 0:
                # A `{max = 0}` clause this fixture MEETS cannot also violate it;
                # the ceiling half for a zero-measured key is exercised by the
                # in-window cell below and by the min-violation cell above.
                continue
            exp = {"renderComposition": {"gating": True,
                                         key: {"max": measured - 1}}}
            res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
            self.assertEqual(rc.STATUS_FAIL, res.status, key)
            self.assertEqual(("renderComposition.%s %d > max %d"
                              % (key, measured, measured - 1),),
                             res.mismatches, key)

    def test_each_promoted_key_passes_inside_its_window(self):
        for key, measured in self.PROMOTED.items():
            exp = {"renderComposition": {"gating": True,
                                         key: {"min": measured,
                                               "max": measured + 3}}}
            res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
            self.assertEqual(rc.STATUS_PASS, res.status, (key, res.mismatches))
            self.assertEqual((), res.armed_mismatches, key)
            # ... and the bare-int exact pin agrees with the measurement.
            exp = {"renderComposition": {"gating": True, key: measured}}
            self.assertEqual(rc.STATUS_PASS, rc.evaluate_render_composition(
                exp, build(POSITIVE_MANIFEST)).status, key)

    def test_an_absent_facet_under_a_declared_window_is_a_named_mismatch(self):
        """ABSENT + WINDOWED = MISMATCH, the decision recorded on
        `_check_windows_against_facets`. It is unreachable through the parser
        today (the cell below pins every window key to an unconditional facet
        key), so it is driven at the helper: a defaulted zero would PASS a
        `{max = 0}` clause over a surface that never ran."""
        mismatches = []
        rc._check_windows_against_facets(
            {"gating": True, "cycles": {"min": 1},
             "ownershipChanges": {"max": 0}},
            {"dwells": 3},                      # neither key measured
            mismatches)
        self.assertEqual(2, len(mismatches))
        for key in ("cycles", "ownershipChanges"):
            self.assertTrue(
                any(m.startswith("renderComposition.%s: declared but NOT "
                                 "MEASURED" % key) for m in mismatches),
                (key, mismatches))
        # The measured key beside them still evaluates normally.
        mismatches = []
        rc._check_windows_against_facets({"dwells": {"min": 9}},
                                         {"dwells": 3}, mismatches)
        self.assertEqual(["renderComposition.dwells 3 < min 9"], mismatches)

    def test_every_window_key_is_an_unconditional_facet_key(self):
        """Why the absent branch above is unreachable, and the guard that keeps
        it so: a window key whose facet could go missing would be a window
        answered by a default. Checked on the positive fixture AND on a minimal
        one that measures nothing but the header."""
        minimal = build("RENDER_MANIFEST\n{\n\tschemaVersion = 1\n}\n")
        for snap in (build(POSITIVE_MANIFEST), minimal):
            facets = rc.observed_composition_facets(snap)["renderComposition"]
            for key in rc.RENDER_COMPOSITION_WINDOW_KEYS:
                self.assertIn(key, facets)
                self.assertIsInstance(facets[key], int)

    def test_the_original_three_keys_are_unchanged_by_the_extension(self):
        """The promotion added keys; it did not move the three that were there.
        Same mismatch spellings, same numbers, off the same fixture."""
        for key, measured, floor in (("dwells", 8, 99), ("cycles", 4, 9),
                                     ("unevaluable", 1, 7)):
            exp = {"renderComposition": {"gating": True, key: {"min": floor}}}
            res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
            self.assertEqual(("renderComposition.%s %d < min %d"
                              % (key, measured, floor),), res.mismatches, key)

    def test_an_armed_block_gates_on_fail_findings_too(self):
        # The findings ARE the module; a block that armed but let a FAIL finding
        # through would be fail-open.
        exp = {"renderComposition": dict(self.POS["renderComposition"],
                                         gating=True)}
        snap = build(variant(("angleRad = 0.05", "angleRad = 0.25")))
        res = rc.evaluate_render_composition(exp, snap)
        self.assertEqual(rc.STATUS_FAIL, res.status)
        self.assertTrue(any("RC-SEAM" in m for m in res.armed_mismatches))

    def test_the_same_fixture_only_reports_when_unarmed(self):
        snap = build(variant(("angleRad = 0.05", "angleRad = 0.25")))
        res = rc.evaluate_render_composition(self.POS, snap)
        self.assertEqual(rc.STATUS_REPORT, res.status)
        self.assertEqual((), res.armed_mismatches)
        self.assertTrue(any("RC-SEAM" in m for m in res.mismatches))

    def test_the_unevaluable_ceiling_is_the_honest_anti_vacuity_gate(self):
        # A run where nothing could be measured must not pass just because
        # nothing red. The `unevaluable` window is the key that says so.
        exp = {"renderComposition": {"gating": True, "unevaluable": {"max": 0}}}
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_FAIL, res.status)
        self.assertEqual(("renderComposition.unevaluable 1 > max 0",),
                         res.mismatches)
        self.assertEqual(1, sum(res.unevaluable.values()))
        # ... and the same fixture PASSES the ceiling it actually meets, so the cell
        # is testing the gate rather than a fixture that can never satisfy it.
        exp = {"renderComposition": {"gating": True, "unevaluable": {"max": 1}}}
        self.assertEqual(
            rc.STATUS_PASS,
            rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST)).status)

    def test_warp_buckets_are_info_unarmed_and_fail_armed(self):
        declared = {"warpBuckets": ["warp1x", "warpHigh"]}
        res = rc.evaluate_render_composition(
            {"renderComposition": declared}, build(POSITIVE_MANIFEST))
        warp = [f for f in res.findings if f.rule_id == rc.RULE_WARP]
        self.assertEqual(1, len(warp))
        self.assertEqual(rc.LEVEL_INFO, warp[0].level)
        self.assertEqual(rc.STATUS_REPORT, res.status)
        armed = dict(declared, gating=True)
        res = rc.evaluate_render_composition(
            {"renderComposition": armed}, build(POSITIVE_MANIFEST))
        warp = [f for f in res.findings if f.rule_id == rc.RULE_WARP]
        self.assertEqual(rc.LEVEL_FAIL, warp[0].level)
        self.assertEqual(rc.STATUS_FAIL, res.status)
        self.assertIn("warpHigh", warp[0].target)

    def test_require_seam_kinds_is_consumed_by_rc_seam(self):
        # NOT the key's negative control: `switch-continuation` reds the RULE but
        # is refused by the pre-launch validator, so no spec could fly it. The
        # shippable inversion is
        # `NegativeControlTests.test_an_armed_absent_seam_kind_reds_with_a_SHIPPABLE_declaration`.
        exp = {"renderComposition": {"gating": True,
                                     "requireSeamKinds": ["switch-continuation"]}}
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        seam = [f for f in res.findings if f.rule_id == rc.RULE_SEAM]
        self.assertEqual(1, len(seam))
        self.assertEqual(rc.LEVEL_FAIL, seam[0].level)
        self.assertEqual(rc.STATUS_FAIL, res.status)
        # The kinds the fixture DOES carry are satisfied silently.
        exp = {"renderComposition": {"gating": True,
                                     "requireSeamKinds": ["rigid", "flexible-soi"],
                                     "dwells": {"min": 1}}}
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_PASS, res.status, res.mismatches)

    def test_result_shape_is_the_saveparse_row_shape_plus_findings(self):
        res = rc.evaluate_render_composition(self.POS, build(POSITIVE_MANIFEST))
        for attr in ("status", "gating", "mismatches", "armed_mismatches",
                     "observed", "blocks", "armed_blocks", "parsed",
                     "parse_error", "findings", "unevaluable"):
            self.assertTrue(hasattr(res, attr), attr)
        self.assertIsInstance(res.findings, tuple)
        self.assertIsInstance(res.mismatches, tuple)


# ---------------------------------------------------------------------------
# NEGATIVE CONTROLS: every armed assertion key must be able to RED, and the
# result must record WHICH block it evaluated.
#
# Provenance (2026-08-25, V24W run `2026-08-25_1811`). The lane's first negative
# control was applied by substring-replacing the spec's
# `warpBuckets = ["warp100", "warp1000"]` line; the spec quotes that same
# literal in two RATIONALE COMMENTS ahead of the real key, so the replace hit a
# comment and the flight evaluated the UNINVERTED block. The run PASSed, and the
# PASS was correct - but for an afternoon it read as a fail-open, because
# NOTHING the run wrote to disk said which block had been evaluated. Two
# separate things came out of that and both are pinned here: the clause really
# does red (proved offline against that run's own manifest AND replayed through
# every committed version of this module), and the result now carries
# `declared`.
#
# `ARMED_RED_RECIPES` is the anti-vacuity meta-surface: one RED recipe and one
# SATISFIED counterpart per assertion key. The registry is asserted EQUAL to
# `rc.RENDER_COMPOSITION_ASSERTION_KEYS`, so a future key cannot ship without a
# demonstration that it can red - which is exactly the property a negative
# control is supposed to establish per key, and which nothing enforced before.
# ---------------------------------------------------------------------------

# Measured by the positive fixture (see FacetTests): dwells 8, cycles 4,
# unevaluable 1, warp {1x 460, 100 80, 1000 0, High 0, Phys 0},
# seams {rigid 2, flexible-soi 1}. Each RED value contradicts a measurement on
# the recipe's fixture; each SATISFIED value holds against the SAME fixture, so
# the pair tests the gate rather than a fixture that could never satisfy it.
#
# `requireSeamKinds` needs its own fixture and that is the point of carrying one
# per recipe: the positive manifest carries BOTH requirable kinds, and the
# requirable vocabulary is exactly those two (`rigid`, `flexible-soi`) - so
# against POSITIVE_MANIFEST no SHIPPABLE declaration of that key can red at all.
# The pre-existing cell inverted it with `switch-continuation`, which reds the
# rule but is a token `validate_render_composition_expectations` refuses before
# launch, i.e. a control that could never fly. The honest control demotes one
# seam record to `none` (a real emitted token, and not `rigid`, so the
# body-change clause stays quiet) and requires the kind that is now absent.
ARMED_RED_RECIPES = {
    # key: (red value, satisfied value, fixture text)
    "dwells": ({"max": 0}, {"min": 1, "max": 32}, POSITIVE_MANIFEST),
    "cycles": ({"min": 99}, {"min": 1}, POSITIVE_MANIFEST),
    "unevaluable": ({"max": 0}, {"max": 10}, POSITIVE_MANIFEST),
    # The promoted key - measured 4 on the positive fixture.
    "ownershipChanges": ({"max": 0}, {"min": 1, "max": 16}, POSITIVE_MANIFEST),
    "warpBuckets": (["warpHigh"], ["warp1x", "warp100"], POSITIVE_MANIFEST),
    "requireSeamKinds": (["flexible-soi"], ["rigid"],
                         variant(("kind = flexible-soi", "kind = none"))),
}


class NegativeControlTests(unittest.TestCase):

    def armed(self, **keys):
        return {"renderComposition": dict(keys, gating=True)}

    def test_the_1811_shape_an_armed_uncovered_bucket_reds(self):
        # The exact shape run `2026-08-25_1811` was MEANT to fly: the lane's real
        # armed block with `warpBuckets` inverted to the bucket its own histogram
        # measured at zero, twice. One FAIL finding, one mismatch, and the
        # mismatch is the verdict-driving kind.
        exp = self.armed(dwells={"min": 1, "max": 32},
                         unevaluable={"max": 10},
                         warpBuckets=["warpHigh"],
                         requireSeamKinds=["rigid", "flexible-soi"])
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_FAIL, res.status)
        warp = [f for f in res.findings if f.rule_id == rc.RULE_WARP]
        self.assertEqual(1, len(warp))
        self.assertEqual(rc.LEVEL_FAIL, warp[0].level)
        self.assertEqual("warpBuckets.warpHigh", warp[0].target)
        self.assertEqual(1, len(res.mismatches))
        self.assertIn("warpHigh", res.mismatches[0])
        self.assertIn("counted zero frames", res.mismatches[0])
        # armed => the mismatch drives `render_composition_mismatch`.
        self.assertEqual(res.mismatches, res.armed_mismatches)
        # ... and the SAME block with the covered buckets passes clean, which is
        # what the flight actually flew and actually recorded.
        exp = self.armed(dwells={"min": 1, "max": 32},
                         unevaluable={"max": 10},
                         warpBuckets=["warp1x", "warp100"],
                         requireSeamKinds=["rigid", "flexible-soi"])
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_PASS, res.status, res.mismatches)
        self.assertEqual((), res.mismatches)
        self.assertEqual([], [f for f in res.findings
                              if f.rule_id == rc.RULE_WARP])

    def test_an_uncovered_bucket_is_report_only_when_the_block_is_unarmed(self):
        # Same fault, unarmed: the finding is RAISED at the report level and
        # carried in `findings` + the census, and it drives no verdict.
        exp = {"renderComposition": {"dwells": {"min": 1},
                                     "warpBuckets": ["warpHigh"]}}
        res = rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_REPORT, res.status)
        warp = [f for f in res.findings if f.rule_id == rc.RULE_WARP]
        self.assertEqual([rc.LEVEL_INFO], [f.level for f in warp])
        self.assertIn("warpHigh", warp[0].target)
        census = res.observed[rc.RENDER_COMPOSITION_BLOCK]["findings"]
        self.assertEqual(1, census[rc.LEVEL_INFO][rc.RULE_WARP])
        self.assertEqual((), res.armed_mismatches)
        # AND IT IS NOT A MISMATCH, deliberately: `mismatches` flattens the
        # FAIL-level findings only, so a report-only rule fault lives in
        # `findings` while a report-only WINDOW miss lives in `mismatches`. An
        # operator reading a report-only run before arming has to read BOTH -
        # the run.py "report-only mismatch(es)" WARN line does not mention it.
        self.assertEqual((), res.mismatches)
        window_miss = rc.evaluate_render_composition(
            {"renderComposition": {"dwells": {"max": 0}}},
            build(POSITIVE_MANIFEST))
        self.assertEqual(rc.STATUS_REPORT, window_miss.status)
        self.assertEqual(("renderComposition.dwells 8 > max 0",),
                         window_miss.mismatches)

    def test_an_armed_absent_seam_kind_reds_with_a_SHIPPABLE_declaration(self):
        # `requireSeamKinds` is the other list key and it had never been
        # negative-controlled with a declaration that could actually fly: the
        # pre-existing cell inverts it with `switch-continuation`, which reds the
        # rule but is refused by the pre-launch validator, and the positive
        # fixture carries BOTH tokens the validator does admit. So the control
        # has to move the FIXTURE: demote the one flexible-soi seam to `none`
        # (a real emitted token; not `rigid`, so the body-change clause stays
        # quiet) and require the kind that is now absent.
        self.assertEqual(("rigid", "flexible-soi"), rc.SEAM_KINDS_REQUIRABLE)
        text = variant(("kind = flexible-soi", "kind = none"))
        self.assertEqual([], rc.validate_render_composition_expectations(
            {"gating": True, "requireSeamKinds": ["flexible-soi"]}))
        res = rc.evaluate_render_composition(
            self.armed(requireSeamKinds=["flexible-soi"]), build(text))
        self.assertEqual(rc.STATUS_FAIL, res.status)
        seam = [f for f in res.findings if f.rule_id == rc.RULE_SEAM]
        self.assertEqual([rc.LEVEL_FAIL], [f.level for f in seam])
        self.assertEqual("requireSeamKinds", seam[0].target)
        self.assertEqual(res.mismatches, res.armed_mismatches)
        # The kind the same fixture DOES carry is satisfied silently.
        res = rc.evaluate_render_composition(
            self.armed(requireSeamKinds=["rigid"]), build(text))
        self.assertEqual(rc.STATUS_PASS, res.status, res.mismatches)
        # Report-only mirror: the fault is RAISED at the report level, and it
        # moves no verdict.
        res = rc.evaluate_render_composition(
            {"renderComposition": {"requireSeamKinds": ["flexible-soi"]}},
            build(text))
        self.assertEqual(rc.STATUS_REPORT, res.status)
        self.assertEqual([rc.LEVEL_INFO],
                         [f.level for f in res.findings
                          if f.rule_id == rc.RULE_SEAM])
        self.assertEqual((), res.armed_mismatches)

    def test_every_armed_assertion_key_has_a_demonstrated_red(self):
        # THE ANTI-VACUITY META-CELL. A key that no cell can make red is a key
        # nobody can negative-control on a flight either, and it would ship
        # looking armed. Adding a key to RENDER_COMPOSITION_ASSERTION_KEYS
        # without a recipe reds HERE.
        self.assertEqual(sorted(rc.RENDER_COMPOSITION_ASSERTION_KEYS),
                         sorted(ARMED_RED_RECIPES))
        for key, (red_value, ok_value, text) in sorted(ARMED_RED_RECIPES.items()):
            with self.subTest(key=key):
                # The recipe is a VALID spec declaration - a control the
                # pre-launch validator would refuse could never fly, so it
                # demonstrates nothing about what a flight can catch.
                self.assertEqual([], rc.validate_render_composition_expectations(
                    {"gating": True, key: red_value}), key)
                res = rc.evaluate_render_composition(
                    self.armed(**{key: red_value}), build(text))
                self.assertEqual(rc.STATUS_FAIL, res.status, key)
                self.assertTrue(res.mismatches, key)
                self.assertEqual(res.mismatches, res.armed_mismatches, key)
                # The red names its OWN key, so a control cannot be satisfied by
                # some unrelated clause redding.
                self.assertTrue(any(key in m for m in res.mismatches),
                                (key, res.mismatches))
                # ... and the satisfiable counterpart passes ON THE SAME
                # FIXTURE, so the recipe measures the gate and not an impossible
                # manifest.
                ok = rc.evaluate_render_composition(
                    self.armed(**{key: ok_value}), build(text))
                self.assertEqual(rc.STATUS_PASS, ok.status, (key, ok.mismatches))

    def test_the_result_records_the_block_it_evaluated(self):
        # The audit surface the 1811 confusion cost an afternoon for: the result
        # says WHAT was asserted, not just that something was.
        block = {"gating": True, "warpBuckets": ["warpHigh"]}
        res = rc.evaluate_render_composition({"renderComposition": block},
                                             build(POSITIVE_MANIFEST))
        self.assertEqual(block, res.declared)
        # A COPY: mutating the spec afterwards cannot rewrite the record of what
        # ran (and mutating the record cannot rewrite the spec).
        self.assertIsNot(block, res.declared)
        res.declared["warpBuckets"].append("warp1x")
        self.assertEqual(["warpHigh"], block["warpBuckets"])
        # Undeclared => None, never an empty dict: absent is not "declared
        # nothing", the same rule the facets follow.
        self.assertIsNone(rc.evaluate_render_composition(
            {}, build(POSITIVE_MANIFEST)).declared)

    def test_the_block_is_recorded_even_when_the_manifest_is_unreadable(self):
        # A control flight whose manifest never landed still has to be able to
        # say which assertion it was carrying - otherwise the retry is flown
        # blind, which is the same blindness in a different disguise.
        block = {"gating": True, "warpBuckets": ["warpHigh"]}
        for label, snap in (("absent", None),
                            ("unparsed", rc.parse_render_manifest("GAME\n{\n}\n"))):
            with self.subTest(label):
                res = rc.evaluate_render_composition(
                    {"renderComposition": block}, snap)
                self.assertEqual(block, res.declared)
                self.assertEqual(rc.STATUS_FAIL, res.status)

    def test_the_standalone_block_accessor_agrees_with_the_result(self):
        # `run.py`'s driver-INVALID skip never reaches an evaluation, so it reads
        # the block through the accessor; the two must not drift.
        exp = {"renderComposition": {"gating": True, "dwells": {"min": 1}}}
        self.assertEqual(
            rc.evaluate_render_composition(exp, build(POSITIVE_MANIFEST)).declared,
            rc.declared_composition_block(exp))
        self.assertIsNone(rc.declared_composition_block({}))
        self.assertIsNone(rc.declared_composition_block(None))
        # A non-table declaration is not a block (the evaluator's own rule).
        self.assertIsNone(rc.declared_composition_block(
            {"renderComposition": "gating"}))


# ---------------------------------------------------------------------------
# Schema v1.1: the clauses the additive keys made evaluable. Each gets BOTH a
# positive cell (the clause runs and agrees) and a violating cell (the clause
# actually reds), because a clause that can only pass is not a check.
# ---------------------------------------------------------------------------

# The cycle-0 descent event's tail, unique in POSITIVE_MANIFEST (detailB 10400 is
# the cycle-0 entry instant and appears nowhere else).
DESCENT_CYCLE0_TAIL = ("detailB = 10400.0\n\t\t\tdetailC = 0.0\n"
                       "\t\t\tdetailS = Descent\n\t\t\tdetailD = 1700.0")

# The two hold records verbatim, so a variant can delete either wholesale. Built by
# concatenation rather than as a triple-quoted block because the writer emits an
# empty `detailS` as "detailS = " WITH a trailing space, which an editor would
# silently strip out of a literal.
def _hold_block(kind, ut, held):
    return ("\t\tCLOCK_EVENT\n\t\t{\n\t\t\tkind = %s\n\t\t\townerIndex = 0\n"
            "\t\t\tcycleIndex = 0\n\t\t\tut = %s\n\t\t\tdetailA = 0.0\n"
            "\t\t\tdetailB = 1800.0\n\t\t\tdetailC = %s\n\t\t\tdetailS = \n\t\t}\n"
            % (kind, ut, held))


HOLD_ENGAGE_BLOCK = _hold_block("hold-engage", "10500.0", "0.0")
HOLD_RELEASE_BLOCK = _hold_block("hold-release", "10600.0", "100.0")

# A second cycle-0 descent event, inserted before the reaim-window record. Its
# trigger / entry / residual all agree with the recomputation, so ONLY the head
# clause can red on it.
def descent_second_sample(ut, head):
    return ("\t\tCLOCK_EVENT\n\t\t{\n\t\t\tkind = descent-phase\n"
            "\t\t\townerIndex = 1\n\t\t\tcycleIndex = 0\n"
            "\t\t\tut = %s\n\t\t\tdetailA = 10700.0\n\t\t\tdetailB = 10400.0\n"
            "\t\t\tdetailC = 0.0\n\t\t\tdetailS = Descent\n\t\t\tdetailD = %s\n"
            "\t\t}\n" % (ut, head))


ANCHOR_REAIM_WINDOW_EVENT = "\t\tCLOCK_EVENT\n\t\t{\n\t\t\tkind = reaim-window\n"


class SchemaV11ClauseTests(unittest.TestCase):
    """`.scout/schema-v1.1-decisions.md` decisions 1-6, from the Python side."""

    # --- decision 2: RC-HOLD leg 2 -----------------------------------------

    def test_hold_leg_2_runs_and_agrees_on_the_positive_fixture(self):
        # W_N recomputes to 100 s for every cycle of unit A (cadence 4000 is a whole
        # multiple of the 500 s align period, so the realignment is a no-op), and
        # the observed release says the render clock stood still for exactly that.
        _s, (findings, unevaluable, metrics) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        self.assertNotIn(rc.UNEVAL_HOLD_EVIDENCE_ABSENT, unevaluable)
        self.assertNotIn(rc.UNEVAL_HOLD_RELEASE_ABSENT, unevaluable)
        self.assertEqual([100.0], metrics["observedHoldSeconds"])

    def test_hold_leg_2_reds_when_the_render_clock_held_too_long(self):
        _s, (findings, _u, _m) = rules_for(
            variant(("detailC = 100.0", "detailC = 400.0")))
        hold = fails(findings, rc.RULE_HOLD)
        self.assertEqual(1, len(hold))
        self.assertIn("leg 2 (render drift)", hold[0].message)
        self.assertIn("400", hold[0].message)

    def test_hold_leg_2_tolerates_one_frame_step_either_side(self):
        # Tolerance is max(2 s, 2 x the local maxUtStep = 5 s) = 10 s, which is the
        # recorder's own bracketing accuracy - inside it is NOT a finding.
        _s, (inside, _u, _m) = rules_for(
            variant(("detailC = 100.0", "detailC = 109.0")))
        self.assertEqual([], fails(inside, rc.RULE_HOLD))
        _s, (outside, _u, _m) = rules_for(
            variant(("detailC = 100.0", "detailC = 111.0")))
        self.assertEqual(1, len(fails(outside, rc.RULE_HOLD)))

    def test_a_hold_shorter_than_the_warp_step_is_unevaluable_not_a_mismatch(self):
        # Engage with no release: the run was still open at export or its release
        # frame was warped over. Below-resolution is neither a pass nor a red.
        text = POSITIVE_MANIFEST.replace(HOLD_RELEASE_BLOCK, "", 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_RELEASE_ABSENT])

    def test_a_release_with_no_engage_is_a_lost_half_of_the_pair(self):
        text = POSITIVE_MANIFEST.replace(HOLD_ENGAGE_BLOCK, "", 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (findings, _u, _m) = rules_for(text)
        hold = fails(findings, rc.RULE_HOLD)
        self.assertEqual(1, len(hold))
        self.assertIn("no hold-engage", hold[0].message)

    def test_a_hold_run_on_a_unit_with_no_planned_hold_warns_and_is_counted(self):
        # Unit 1 (TrackingStation) plans NO hold: arrivalHoldSeconds = 0 and no
        # launch hold. Re-stamping the fixture's pair onto its ownerIndex is a
        # clock stall the plan cannot account for - wave-1 skipped such a unit
        # outright, which left the pair claimed by no rule at all: "no finding"
        # then meant both "nothing happened" and "nobody looked".
        text = POSITIVE_MANIFEST
        for block in (HOLD_ENGAGE_BLOCK, HOLD_RELEASE_BLOCK):
            text = text.replace(block, block.replace("ownerIndex = 0",
                                                     "ownerIndex = 1"), 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (findings, unevaluable, metrics) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        warns = [f for f in findings
                 if f.level == rc.LEVEL_WARN and f.rule_id == rc.RULE_HOLD]
        self.assertEqual(1, len(warns))
        self.assertIn("no planned hold", warns[0].message)
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_OBSERVED_WITHOUT_PLAN])
        self.assertEqual(2, metrics["holdEventsWithoutPlan"])

    def test_a_unit_whose_windows_fly_their_own_paths_is_counted_not_judged(self):
        # Unit 0 plans a hold of its own and observes a run; with windowPaths the
        # even step no longer says how long either is, whatever the run measured.
        text = POSITIVE_MANIFEST.replace(
            "hasRelaunchSchedule = True",
            "hasRelaunchSchedule = True\n\t\t\twindowPaths = True", 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (findings, unevaluable, metrics) = rules_for(text)
        self.assertEqual([], [f for f in findings if f.rule_id == rc.RULE_HOLD])
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_WINDOW_PATHS])
        self.assertEqual([], metrics["observedHoldSeconds"])

    def test_a_hold_less_unit_with_no_hold_run_says_nothing(self):
        # The other way. Unit 1 plans no hold AND its clock never stalled, so
        # there is nothing to report - the clause must not fire on the mere
        # absence of a plan, or every hold-less unit in every run would warn.
        _s, (findings, unevaluable, metrics) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual([], [f for f in findings
                              if f.level == rc.LEVEL_WARN
                              and f.rule_id == rc.RULE_HOLD])
        self.assertNotIn(rc.UNEVAL_HOLD_OBSERVED_WITHOUT_PLAN, unevaluable)
        self.assertEqual(0, metrics["holdEventsWithoutPlan"])

    def test_a_launch_hold_unit_explains_its_own_runs(self):
        # A LAUNCH hold is a planned stall the plan does not express as a number,
        # so a unit carrying launchHoldEngaged is excluded: its runs ARE planned,
        # they just have no predicted duration to compare against.
        text = POSITIVE_MANIFEST.replace(
            "\t\t\tarrivalHoldSeconds = 0.0",
            "\t\t\tarrivalHoldSeconds = 0.0\n\t\t\tlaunchHoldEngaged = True", 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        for block in (HOLD_ENGAGE_BLOCK, HOLD_RELEASE_BLOCK):
            text = text.replace(block, block.replace("ownerIndex = 0",
                                                     "ownerIndex = 1"), 1)
        _s, (findings, unevaluable, metrics) = rules_for(text)
        self.assertEqual([], [f for f in findings
                              if f.level == rc.LEVEL_WARN
                              and f.rule_id == rc.RULE_HOLD])
        self.assertNotIn(rc.UNEVAL_HOLD_OBSERVED_WITHOUT_PLAN, unevaluable)
        self.assertEqual(0, metrics["holdEventsWithoutPlan"])

    def test_the_release_detail_a_convention_is_pinned(self):
        # detailA on a hold event is the run's 0-BASED WHOLE ORDINAL within its
        # (ownerIndex, cycleIndex). A NON-ORDINAL there is the shape that breaks
        # pairing, so that is what the clause refuses: a fractional or negative
        # value cannot name a run.
        for spelling in ("-1.0", "0.5"):
            with self.subTest(detail_a=spelling):
                _s, (findings, _u, _m) = rules_for(
                    variant(("detailA = 0.0\n\t\t\tdetailB = 1800.0\n"
                             "\t\t\tdetailC = 100.0",
                             "detailA = %s\n\t\t\tdetailB = 1800.0\n"
                             "\t\t\tdetailC = 100.0" % spelling)))
                unknown = fails(findings, rc.RULE_UNKNOWN)
                self.assertEqual(1, len(unknown))
                self.assertIn("detailA", unknown[0].message)
                self.assertIn("run ordinal", unknown[0].message)

    def test_a_second_ordinal_in_the_same_cycle_is_a_legal_pair_not_a_defect(self):
        # THE BREAKING CHANGE: a cycle that stalls twice emits ordinal 0 and
        # ordinal 1. Pairing on (owner, cycle) alone would match run 1's release
        # to run 0's engage; the ordinal is what separates them.
        second = (_hold_block("hold-engage", "10800.0", "0.0")
                  .replace("detailA = 0.0", "detailA = 1.0")
                  + _hold_block("hold-release", "10900.0", "100.0")
                  .replace("detailA = 0.0", "detailA = 1.0"))
        text = POSITIVE_MANIFEST.replace(HOLD_RELEASE_BLOCK,
                                         HOLD_RELEASE_BLOCK + second, 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        snap, (findings, _u, _m) = rules_for(text)
        self.assertEqual(2, len([e for e in snap.clock_events
                                 if e.kind == rc.CLOCK_HOLD_RELEASE]))
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        self.assertEqual([], fails(findings, rc.RULE_UNKNOWN))

    def test_a_second_release_whose_engage_ordinal_is_missing_reds(self):
        # Only the RELEASE half of run 1 is present. Under the old cycle-only
        # pairing it would have silently matched run 0's engage and passed.
        orphan = (_hold_block("hold-release", "10900.0", "100.0")
                  .replace("detailA = 0.0", "detailA = 1.0"))
        text = POSITIVE_MANIFEST.replace(HOLD_RELEASE_BLOCK,
                                         HOLD_RELEASE_BLOCK + orphan, 1)
        _s, (findings, _u, _m) = rules_for(text)
        hold = fails(findings, rc.RULE_HOLD)
        self.assertEqual(1, len(hold))
        self.assertIn("run ordinal", hold[0].message)
        self.assertIn("run=1", hold[0].target)

    # --- leg-2 attribution by frozen loopUT (free-play calibration) ---------

    def test_the_planned_hold_freeze_position_is_composed_the_way_the_clock_is(self):
        # Unit A: spanStart 1000, one cut [1200, +300), arrivalHoldAtUT 1800.
        # compress(1800) = 1500, pos = 500, decompress(1000 + 500) = 1800 - the
        # round trip IS the identity here because the hold instant sits past the
        # cut's END, which is the ordinary case and the one the s15 free-play
        # manifest shows (its expected freeze lands exactly on arrivalHoldAtUT).
        cuts = (rc.LoiterCut(start_ut=1200.0, length_seconds=300.0),)
        self.assertEqual(1800.0, rc.arrival_hold_frozen_loop_ut(1000.0, 1800.0, cuts))
        # And the case that makes "just use arrivalHoldAtUT" wrong: an instant
        # INSIDE a compressed-away run maps to the run's start and re-inflates to
        # its FAR side, naming a loopUT 200 s from the raw instant.
        self.assertEqual(1500.0, rc.arrival_hold_frozen_loop_ut(1000.0, 1300.0, cuts))
        # No hold instant = no knowable position. NaN, never 0.
        self.assertTrue(math.isnan(
            rc.arrival_hold_frozen_loop_ut(1000.0, float("nan"), cuts)))

    def test_a_stall_frozen_somewhere_else_is_counted_not_red(self):
        # THE s15 SHAPE, and the false FAIL this calibration exists to kill. The
        # real free-play manifest carried, on ONE unit: a 12.3 s launch-repay
        # stall frozen at the span END in cycle 6, the genuine arrival hold in
        # cycle 7 frozen exactly at arrivalHoldAtUT, and a third engage still
        # open at scene exit. The old longest-per-cycle rule compared cycle 6's
        # repay stall against cycle 6's 53 299 s arrival-hold prediction and red.
        #
        # Mirrored here: cycle 0 keeps the attributable pair (frozen at 1800, the
        # planned position, 100 s exactly as predicted); cycle 1 gets a 12 s stall
        # frozen at 2000 (the span end, 200 s away - the tolerance is 10 s) plus
        # an engage that never releases.
        stall = (_hold_block("hold-engage", "13000.0", "0.0")
                 .replace("cycleIndex = 0", "cycleIndex = 1")
                 .replace("detailB = 1800.0", "detailB = 2000.0")
                 + _hold_block("hold-release", "13012.0", "12.0")
                 .replace("cycleIndex = 0", "cycleIndex = 1")
                 .replace("detailB = 1800.0", "detailB = 2000.0")
                 + _hold_block("hold-engage", "13500.0", "0.0")
                 .replace("cycleIndex = 0", "cycleIndex = 1")
                 .replace("detailA = 0.0", "detailA = 1.0")
                 .replace("detailB = 1800.0", "detailB = 2000.0"))
        text = POSITIVE_MANIFEST.replace(HOLD_RELEASE_BLOCK,
                                         HOLD_RELEASE_BLOCK + stall, 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (findings, unevaluable, metrics) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_HOLD),
                         [f.as_text() for f in fails(findings, rc.RULE_HOLD)])
        self.assertEqual([], fails(findings, rc.RULE_UNKNOWN))
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_RUN_UNATTRIBUTED])
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_ENGAGED_NEVER_RELEASED])
        # The measurement is still REPORTED - counted-unevaluable is not deleted.
        self.assertEqual([100.0, 12.0], metrics["observedHoldSeconds"])

    def test_the_same_shape_red_under_the_pre_calibration_longest_rule(self):
        # Anti-vacuity for the cell above: without the position test, cycle 1's
        # 12 s stall IS the longest (only) release in its cycle, so it would be
        # compared against W_1 = 100 s and red at delta 88 s against a 10 s
        # tolerance. Asserting that arithmetic directly keeps the fix honest - if
        # the fixture ever stopped being a case the old rule got wrong, the cell
        # above would pass for the wrong reason.
        w1 = rc.per_loop_arrival_hold(100.0, 1, 4000.0, 500.0)
        self.assertEqual(100.0, w1)
        self.assertGreater(abs(12.0 - w1), 10.0)

    def test_an_attributable_release_with_the_wrong_duration_still_reds(self):
        # The true-defect control. Position agrees (detailB is the planned freeze
        # at 1800) so the run IS the arrival hold; the duration does not. That is
        # a genuine render-clock drift and attribution must not swallow it.
        _s, (findings, unevaluable, _m) = rules_for(
            variant(("detailC = 100.0", "detailC = 400.0")))
        hold = fails(findings, rc.RULE_HOLD)
        self.assertEqual(1, len(hold))
        self.assertIn("leg 2 (render drift)", hold[0].message)
        self.assertNotIn(rc.UNEVAL_HOLD_RUN_UNATTRIBUTED, unevaluable)

    def test_attribution_falls_back_when_the_plan_cannot_place_the_hold(self):
        # A unit with no arrivalHoldAtUT cannot say WHERE the clock should freeze.
        # Undecidable attribution must not silently retire leg 2 - the fallback is
        # the pre-calibration longest-per-cycle pick, so the drift still reds.
        text = variant(("\t\t\tarrivalHoldAtUT = 1800.0\n", ""),
                       ("detailC = 100.0", "detailC = 400.0"))
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual(1, len(fails(findings, rc.RULE_HOLD)))
        self.assertNotIn(rc.UNEVAL_HOLD_RUN_UNATTRIBUTED, unevaluable)

    def test_attribution_falls_back_when_no_release_carries_a_position(self):
        # The other half of the fallback: the plan CAN place the hold but the
        # manifest carries no frozen loopUT on any release (a schema-poor or
        # hand-trimmed export). Same rule - fall back rather than stop checking.
        text = variant(("detailA = 0.0\n\t\t\tdetailB = 1800.0\n"
                        "\t\t\tdetailC = 100.0",
                        "detailA = 0.0\n\t\t\tdetailC = 400.0"))
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual(1, len(fails(findings, rc.RULE_HOLD)))
        self.assertNotIn(rc.UNEVAL_HOLD_RUN_UNATTRIBUTED, unevaluable)

    def test_an_engage_that_never_releases_is_counted_not_a_lost_pair(self):
        # Asymmetry with `a release with no engage`, which IS a FAIL: a release is
        # only ever emitted by a run the detector already engaged, so a release
        # alone means the record lost a row. An engage owes nothing yet - a scene
        # exit mid-hold produces exactly this and is not a defect.
        extra = (_hold_block("hold-engage", "13500.0", "0.0")
                 .replace("detailA = 0.0", "detailA = 1.0"))
        text = POSITIVE_MANIFEST.replace(HOLD_ENGAGE_BLOCK,
                                         HOLD_ENGAGE_BLOCK + extra, 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_ENGAGED_NEVER_RELEASED])

    def test_a_unit_with_no_release_at_all_ledgers_one_fact_once(self):
        # The boundary between the two reasons. With NO release anywhere on the
        # unit, `hold-release-absent-below-resolution` already says the run never
        # closed; adding a per-engage count on top would ledger the same fact
        # twice and inflate the unevaluable total for one event.
        text = POSITIVE_MANIFEST.replace(HOLD_RELEASE_BLOCK, "", 1)
        self.assertNotEqual(text, POSITIVE_MANIFEST)
        _s, (_f, unevaluable, _m) = rules_for(text)
        self.assertEqual(1, unevaluable[rc.UNEVAL_HOLD_RELEASE_ABSENT])
        self.assertNotIn(rc.UNEVAL_HOLD_ENGAGED_NEVER_RELEASED, unevaluable)

    # --- decision 3: RC-DESCENT head ---------------------------------------

    def test_the_descent_head_clauses_run_on_the_positive_fixture(self):
        _s, (findings, unevaluable, _m) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual([], fails(findings, rc.RULE_DESCENT))
        self.assertNotIn(rc.UNEVAL_DESCENT_HEAD_ABSENT, unevaluable)

    def test_a_descent_head_before_the_recorded_deorbit_reds(self):
        _s, (findings, _u, _m) = rules_for(variant(
            (DESCENT_CYCLE0_TAIL, DESCENT_CYCLE0_TAIL.replace("1700.0", "1600.0"))))
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent))
        self.assertIn("BEFORE the recording's own deorbit", descent[0].message)

    def test_a_descent_head_that_goes_backwards_inside_one_cycle_reds(self):
        text = variant(
            (DESCENT_CYCLE0_TAIL, DESCENT_CYCLE0_TAIL.replace("1700.0", "1800.0")),
            (ANCHOR_REAIM_WINDOW_EVENT,
             descent_second_sample("10900.0", "1750.0") + ANCHOR_REAIM_WINDOW_EVENT))
        _s, (findings, _u, _m) = rules_for(text)
        descent = fails(findings, rc.RULE_DESCENT)
        self.assertEqual(1, len(descent))
        self.assertIn("BACKWARDS inside one cycle", descent[0].message)

    def test_a_forward_head_across_two_samples_of_one_cycle_does_not_red(self):
        # The mirror of the cell above: same shape, head moving forward. Without
        # this the backwards cell could be passing for the wrong reason.
        text = variant(
            (ANCHOR_REAIM_WINDOW_EVENT,
             descent_second_sample("10900.0", "1900.0") + ANCHOR_REAIM_WINDOW_EVENT))
        _s, (findings, _u, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_DESCENT))

    def test_a_head_that_re_anchors_each_cycle_is_not_a_backwards_head(self):
        # The positive fixture's two events are cycles 0 and 1 and BOTH carry head
        # 1700: every cycle re-anchors the clip at the recorded deorbit instant. A
        # monotonicity check across cycles would red the loop working correctly.
        s = build(POSITIVE_MANIFEST)
        heads = [(e.cycle_index, e.detail_d) for e in s.clock_events
                 if e.kind == "descent-phase"]
        self.assertEqual([(0, 1700.0), (1, 1700.0)], heads)
        self.assertEqual([], fails(rc.evaluate_rules(s, None)[0], rc.RULE_DESCENT))

    # --- decision 4: RC-CUT containment ------------------------------------

    def test_cut_containment_runs_on_the_positive_fixture(self):
        _s, (findings, unevaluable, _m) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual([], fails(findings, rc.RULE_CUT))
        self.assertNotIn(rc.UNEVAL_CUT_CONTAINMENT, unevaluable)

    def test_a_dwell_sample_inside_a_cut_reds(self):
        # Unit A's cut is [1200, 1500); moving a dwell's recorded open instant to
        # 1300 means a frame rendered recording the compressor removed.
        _s, (findings, _u, _m) = rules_for(variant((
            "openUT = 10000.0\n\t\t\tcloseUT = 12000.0\n\t\t\topenLoopUT = 1000.0",
            "openUT = 10000.0\n\t\t\tcloseUT = 12000.0\n\t\t\topenLoopUT = 1300.0")))
        cut = fails(findings, rc.RULE_CUT)
        self.assertEqual(1, len(cut))
        self.assertIn("openLoopUT", cut[0].message)
        self.assertIn("compressed away", cut[0].message)

    def test_a_dwell_straddling_a_cut_is_not_a_violation(self):
        # The positive fixture's recA0 dwells open at 1000 and close at 1600, either
        # side of the [1200, 1500) cut: the compressor is a DISCONTINUITY in the
        # recorded clock, not a break in the dwell key, so one dwell legitimately
        # spans one. Flagging that would red the compressor working as designed.
        s = build(POSITIVE_MANIFEST)
        spanning = [d for d in s.dwells
                    if d.open_loop_ut == 1000.0 and d.close_loop_ut == 1600.0]
        self.assertTrue(spanning)
        self.assertEqual([], fails(rc.evaluate_rules(s, None)[0], rc.RULE_CUT))

    def test_cut_containment_is_unevaluable_without_the_recorded_clock(self):
        # A schema-v1 manifest (or a dwell whose member mapped to no unit) carries
        # no recorded-clock stamps, and the clause must say so rather than pass.
        text = POSITIVE_MANIFEST
        for old in ("\t\t\topenLoopUT = 1000.0\n\t\t\tcloseLoopUT = 1600.0\n",
                    "\t\t\topenLoopUT = 1600.0\n\t\t\tcloseLoopUT = 2000.0\n"):
            text = text.replace(old, "")
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_CUT))
        self.assertEqual(1, unevaluable[rc.UNEVAL_CUT_CONTAINMENT])

    # --- decision 5: ownerIndex attribution --------------------------------

    def test_owner_index_attributes_dwells_without_guessing(self):
        s = build(POSITIVE_MANIFEST)
        unit_a, unit_b = s.units
        self.assertEqual({0}, {d.owner_index for d in rc._dwells_for_unit(s, unit_a)})
        self.assertEqual({1}, {d.owner_index for d in rc._dwells_for_unit(s, unit_b)})
        self.assertEqual(4, len(rc._dwells_for_unit(s, unit_a)))

    def test_attribution_falls_back_to_rec_ids_without_an_owner_index(self):
        text = POSITIVE_MANIFEST
        for owner in ("\t\t\townerIndex = 0\n", "\t\t\townerIndex = 1\n"):
            text = text.replace(owner, "")
        s = build(text)
        self.assertEqual({None}, {d.owner_index for d in s.dwells})
        self.assertEqual(4, len(rc._dwells_for_unit(s, s.units[0])))

    # --- decision 1: the exact stock-table row -----------------------------

    def test_leg_1_passes_cleanly_when_the_named_body_agrees(self):
        # The mirror of test_leg_1_uses_the_exact_row_when_a_body_name_is_present:
        # naming the RIGHT body must silence the near-match heuristic entirely, not
        # merely change which row it guessed.
        text = variant(("\t\t\tlaunchHoldEngaged = True",
                        "\t\t\tlaunchBodyName = Kerbin\n\t\t\tlaunchHoldEngaged = True"))
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_CONST))
        # Only the (unnamed) destination primitive stays unidentified.
        self.assertEqual(1, unevaluable[rc.UNEVAL_PRIMITIVE_BODY_UNKNOWN])

    def test_a_named_body_the_table_does_not_carry_is_unevaluable(self):
        text = variant(("\t\t\tlaunchHoldEngaged = True",
                        "\t\t\tlaunchBodyName = Laythe\n\t\t\tlaunchHoldEngaged = True"))
        _s, (findings, unevaluable, _m) = rules_for(text)
        self.assertEqual([], fails(findings, rc.RULE_CONST))
        self.assertEqual(2, unevaluable[rc.UNEVAL_PRIMITIVE_BODY_UNKNOWN])


class ShippedSampleSchemaV11Tests(unittest.TestCase):
    """The v1.1 keys as the SHIPPED C# writer actually emits them."""

    def setUp(self):
        import os
        lib_dir = os.path.dirname(os.path.abspath(__file__))
        repo_root = os.path.dirname(os.path.dirname(lib_dir))
        path = os.path.join(repo_root, "Source", "Parsek.Tests", "Fixtures",
                            "RenderManifest", "sample-manifest.txt")
        with open(path, "r", encoding="utf-8") as fh:
            self.snap = rc.parse_render_manifest(fh.read())
        self.assertTrue(self.snap.parsed, self.snap.error)

    def test_the_writer_emits_the_body_names_and_leg_1_uses_the_exact_row(self):
        unit = self.snap.units[0]
        self.assertEqual("Kerbin", unit.launch_body_name)
        self.assertEqual("Duna", unit.destination_body_name)
        findings, unevaluable, _m = rc.evaluate_rules(self.snap, None)
        # Kerbin's row matches exactly; Duna is not in the ratified rotation table,
        # so that primitive is unevaluable rather than red.
        self.assertEqual([], fails(findings, rc.RULE_CONST))
        self.assertEqual(1, unevaluable[rc.UNEVAL_PRIMITIVE_BODY_UNKNOWN])

    def test_the_writer_emits_the_hold_pair_and_leg_2_agrees(self):
        kinds = {e.kind for e in self.snap.clock_events}
        self.assertIn(rc.CLOCK_HOLD_ENGAGE, kinds)
        self.assertIn(rc.CLOCK_HOLD_RELEASE, kinds)
        releases = [e for e in self.snap.clock_events
                    if e.kind == rc.CLOCK_HOLD_RELEASE]
        release = releases[0]
        self.assertEqual(1, release.cycle_index)
        # detailA is the RUN ORDINAL, not a repeat of cycleIndex - the fixture is
        # authored so the two are visibly different numbers (cycle 1, ordinal 0).
        self.assertAlmostEqual(0.0, release.detail_a)
        self.assertEqual(0, rc._hold_run_ordinal(release))
        self.assertAlmostEqual(3600.0, release.detail_c)
        findings, _u, _m = rc.evaluate_rules(self.snap, None)
        self.assertEqual([], fails(findings, rc.RULE_HOLD))

    def test_the_writer_emits_two_runs_in_one_cycle_and_both_pair_up(self):
        # "One pair per (owner, cycle)" is NO LONGER TRUE. Pairing on the cycle
        # alone would match the second release to the first engage; the key is
        # (ownerIndex, cycleIndex, detailA ordinal).
        engages = [e for e in self.snap.clock_events
                   if e.kind == rc.CLOCK_HOLD_ENGAGE]
        releases = [e for e in self.snap.clock_events
                    if e.kind == rc.CLOCK_HOLD_RELEASE]
        self.assertEqual(2, len(engages))
        self.assertEqual(2, len(releases))
        self.assertEqual({(4, 1, 0), (4, 1, 1)},
                         {(e.owner_index, e.cycle_index, rc._hold_run_ordinal(e))
                          for e in engages})
        self.assertEqual({(4, 1, 0), (4, 1, 1)},
                         {(e.owner_index, e.cycle_index, rc._hold_run_ordinal(e))
                          for e in releases})
        # Both runs are on ONE cycle index, so the ordinal is the only thing that
        # separates them.
        self.assertEqual({1}, {e.cycle_index for e in engages + releases})
        findings, _u, _m = rc.evaluate_rules(self.snap, None)
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        self.assertEqual([], [f for f in fails(findings, rc.RULE_UNKNOWN)
                              if "detailA" in f.message])

    def test_the_writer_emits_detail_d_only_on_the_descent_event(self):
        for e in self.snap.clock_events:
            self.assertEqual(e.kind == "descent-phase", math.isfinite(e.detail_d),
                             e.kind)
        descent = [e for e in self.snap.clock_events
                   if e.kind == "descent-phase"][0]
        self.assertAlmostEqual(7250.0, descent.detail_d)

    def test_the_writer_emits_the_dwell_recorded_clock_and_owner(self):
        d = self.snap.dwells[0]
        self.assertEqual(4, d.owner_index)
        self.assertAlmostEqual(1000.0, d.open_loop_ut)
        self.assertAlmostEqual(1010.0, d.close_loop_ut)

    def test_the_boundary_overlap_secondary_carries_the_pinned_indices(self):
        # cycleIndex is the PRIMARY N, detailA the SECONDARY N+1. The gate RC-CYCLE
        # recomputes lives at N+1, so reading cycleIndex as the secondary would test
        # the wrong window - and on this sample it would red a correct event.
        ev = [e for e in self.snap.clock_events
              if e.kind == "boundary-overlap-secondary"][0]
        self.assertEqual(0, ev.cycle_index)
        self.assertAlmostEqual(1.0, ev.detail_a)
        findings, _u, _m = rc.evaluate_rules(self.snap, None)
        self.assertEqual([], fails(findings, rc.RULE_CYCLE))


class CycleMembershipTests(unittest.TestCase):
    """RC-CYCLE buckets a dwell by its MIDPOINT, not by its open UT."""

    def test_a_dwell_opening_either_side_of_a_rollover_keeps_its_cycle(self):
        # Unit 0's rollover is at 14000 and its second Ascent dwell opens exactly
        # there. Nudging that open one second either way is pure sampling phase -
        # the frame that happened to land first - yet under open-UT bucketing it
        # MOVES the dwell into the neighbouring cycle, changing the role structure
        # the isomorphism clause compares and reporting two identical cycles as
        # differing. Its midpoint (14999.5 / 15000.5) stays put either way.
        for open_ut in ("13999.0", "14001.0"):
            with self.subTest(openUT=open_ut):
                _s, (findings, _u, _m) = rules_for(
                    variant(("\t\t\topenUT = 14000.0",
                             "\t\t\topenUT = " + open_ut)))
                self.assertEqual([], [f for f in findings
                                      if f.rule_id == rc.RULE_CYCLE])

    def test_a_dwell_that_really_moves_cycles_still_changes_the_roles(self):
        # Anti-vacuity: the midpoint is not a blanket "never re-bucket". Retiming
        # the same dwell wholly into cycle 0 moves its midpoint with it, and the
        # role structures genuinely differ.
        _s, (findings, _u, _m) = rules_for(
            variant(("\t\t\topenUT = 14000.0\n\t\t\tcloseUT = 16000.0",
                     "\t\t\topenUT = 12500.0\n\t\t\tcloseUT = 13000.0")))
        self.assertTrue([f for f in findings if f.rule_id == rc.RULE_CYCLE])


# ---------------------------------------------------------------------------
# The review-pass clauses: the TRUNCATED token family, the RC-COVER resolution
# model, the RATIFIED_SKIP hull, and the closed-interval RC-OWN endpoints.
# ---------------------------------------------------------------------------


class TruncationTokenTests(unittest.TestCase):
    """One admission helper now runs every append site, so a section is
    truncated under FOUR spellings. Reading only the plain token would let a
    family-cap or whole-export drop read as a clean pass."""

    def _cover_and_uneval(self, extra_record):
        _s, (findings, unevaluable, _m) = rules_for(
            variant(COVER_GAP, (ANCHOR_OBSERVED_END, extra_record)))
        return findings, unevaluable

    def test_the_plain_per_pid_token_still_stands_down_rc_cover(self):
        findings, _u = self._cover_and_uneval(truncated_record("DWELL", pid=5001,
                                                               kind="dwell"))
        self.assertEqual([], fails(findings, rc.RULE_COVER))

    def test_the_family_cap_global_suffix_stands_down_rc_cover(self):
        # `DWELL` -> `DWELL:global` with pid 0 is what a FAMILY cap drop now
        # writes. Before the suffix was modelled this read as a clean pass.
        findings, unevaluable = self._cover_and_uneval(
            truncated_record("DWELL:global"))
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(5, unevaluable["truncated-section-dwell:global"])

    def test_the_whole_export_ceiling_stands_down_every_section(self):
        # ALL:global truncates from some point onward, so NO section is complete.
        findings, _u = self._cover_and_uneval(truncated_record("ALL:global"))
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        for section in ("DWELL", "CLOCK_EVENT", "RATIFIED_SKIP", "TRANSITION"):
            with self.subTest(section=section):
                self.assertTrue(rc._Ctx(
                    rc.parse_render_manifest(fill(variant(
                        (ANCHOR_OBSERVED_END,
                         truncated_record("ALL:global"))))),
                    None).section_truncated(section))

    def test_the_dedupe_exhausted_row_truncates_clock_event_and_only_it(self):
        snap = rc.parse_render_manifest(fill(variant(
            (ANCHOR_OBSERVED_END,
             truncated_record("CLOCK_EVENT:dedupe-exhausted",
                              kind="dedupe-exhausted")))))
        ctx = rc._Ctx(snap, None)
        self.assertTrue(ctx.section_truncated("CLOCK_EVENT"))
        # ...and nothing else. The dedupe table is per-clock-event; reading it as
        # a global stand-down would silence rules it says nothing about.
        self.assertFalse(ctx.section_truncated("DWELL"))
        self.assertFalse(ctx.section_truncated("RATIFIED_SKIP"))

    def test_the_marker_list_overflow_row_stands_down_every_section(self):
        # `TRUNCATED:global` / `distinct-key-overflow` is the writer's RESERVED
        # row for the moment the marker LIST itself hits MaxTruncationRecords:
        # from then on a drop is still counted but STOPS NAMING ITS SECTION. It
        # therefore says the same thing ALL:global says - some records went
        # missing and we no longer know from where - so reading it as "only the
        # TRUNCATED section is incomplete" would let a real drop pass a rule that
        # checked its own section and found nothing.
        overflow = truncated_record(rc.TRUNCATED_OVERFLOW_SECTION,
                                    kind=rc.TRUNCATED_OVERFLOW_KIND)
        findings, _u = self._cover_and_uneval(overflow)
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        ctx = rc._Ctx(rc.parse_render_manifest(fill(variant(
            (ANCHOR_OBSERVED_END, overflow)))), None)
        for section in rc.OBSERVED_SECTIONS:
            with self.subTest(section=section):
                self.assertTrue(ctx.section_truncated(section))

    def test_an_untruncated_manifest_answers_no_for_every_section(self):
        ctx = rc._Ctx(rc.parse_render_manifest(fill(POSITIVE_MANIFEST)), None)
        for section in rc.OBSERVED_SECTIONS:
            with self.subTest(section=section):
                self.assertFalse(ctx.section_truncated(section))


class CoverResolutionModelTests(unittest.TestCase):
    """RC-COVER's dark-window arithmetic: what counts as evidence of the local
    sampling rate, and what happens when there is none."""

    def test_the_positive_fixture_has_no_gap_to_judge(self):
        _s, (findings, unevaluable, _m) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertNotIn(rc.UNEVAL_COVER_RESOLUTION_ABSENT, unevaluable)

    def test_a_gap_wider_than_the_local_step_reds(self):
        _s, (findings, _u, _m) = rules_for(variant(COVER_GAP))
        cover = fails(findings, rc.RULE_COVER)
        self.assertEqual(1, len(cover))
        self.assertIn("unexplained dark window", cover[0].message)

    def test_no_positive_step_evidence_is_unevaluable_never_a_red(self):
        # THE FLOOR BUG: with every step stamped 0 the old code compared the gap
        # against a resolution of 0.0, so EVERY dark window was "wider than the
        # resolution" and red - turning "the manifest never measured the sampling
        # rate" into a defect report.
        text = fill(variant(COVER_GAP)).replace("maxUtStep = 5.0",
                                                "maxUtStep = 0.0")
        snap = rc.parse_render_manifest(text)
        findings, unevaluable, metrics = rc.evaluate_rules(snap, None)
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(1, unevaluable[rc.UNEVAL_COVER_RESOLUTION_ABSENT])
        self.assertEqual(1, metrics["coverResolutionAbsentGaps"])

    def test_the_resolution_helper_refuses_zero_and_nan_as_evidence(self):
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        ctx = rc._Ctx(snap, None)
        unit = snap.units[0]
        covering = [d for d in ctx.dwells_for_unit(unit)]
        self.assertEqual(5.0, rc._cover_resolution(ctx, unit, covering, 11000.0))
        # An in-cycle set with no POSITIVE step falls through to the unit-wide
        # answer; a unit with no positive step anywhere answers None.
        blank = rc.Dwell(pid=9, max_ut_step=0.0, open_ut=0.0, close_ut=1.0)
        self.assertEqual(5.0, rc._cover_resolution(ctx, unit, [blank], 11000.0))
        empty = rc.PlanUnit(host="Flight", owner_index=99)
        self.assertIsNone(rc._cover_resolution(ctx, empty, [blank], 11000.0))


class CoverVisibilityTests(unittest.TestCase):
    """Only a VISIBLE dwell is coverage. The design states RC-COVER as the union
    of VISIBLE dwells plus the cataloged holds / cuts / tail / ratified hidden
    windows - an invisible dwell is a render INTENT that produced no line, so its
    span is dark on screen."""

    # recA0's first dwell, [10000, 12000] of a 10000-14000 cycle.
    ANCHOR_VISIBLE = "\t\t\ttreatment = TracedPath\n\t\t\tvisible = True\n" \
                     "\t\t\tcoverage = InSegment\n\t\t\tframeBody = Kerbin\n" \
                     "\t\t\townerIndex = 0\n\t\t\topenUT = 10000.0"

    def _invisible(self, coverage):
        return variant((self.ANCHOR_VISIBLE,
                        self.ANCHOR_VISIBLE.replace("visible = True",
                                                    "visible = False")
                        .replace("coverage = InSegment",
                                 "coverage = " + coverage)))

    def test_an_invisible_in_segment_dwell_is_not_coverage(self):
        # THE DEFECT CLASS RC-COVER EXISTS FOR: a covering segment exists, the
        # Director opened a dwell for it, and the leg never drew. Feeding that
        # dwell into `covered` let the leg paper over its own darkness.
        _s, (findings, _u, metrics) = rules_for(self._invisible("InSegment"))
        cover = fails(findings, rc.RULE_COVER)
        self.assertEqual(1, len(cover))
        self.assertIn("unexplained dark window", cover[0].message)
        self.assertEqual(1, metrics["coverUnexplainedGaps"])
        self.assertEqual(0, metrics["coverRatifiedHiddenSpans"])

    def test_an_invisible_ratified_hidden_dwell_still_covers(self):
        # The two RATIFIED shapes. Each is a POSITIVE statement about why the
        # span is dark: OutsideWindow says the render window does not reach the
        # instant at all, InInteriorGap is the Director's held interior gap.
        for coverage in rc.RATIFIED_HIDDEN_COVERAGES:
            with self.subTest(coverage=coverage):
                _s, (findings, _u, metrics) = rules_for(self._invisible(coverage))
                self.assertEqual([], fails(findings, rc.RULE_COVER))
                self.assertEqual(0, metrics["coverUnexplainedGaps"])
                self.assertEqual(1, metrics["coverRatifiedHiddenSpans"])

    def test_the_positive_fixture_reports_no_ratified_hidden_span(self):
        # Anti-vacuity for the counter: the clean fixture draws everything, so
        # the ratified-hidden count is a signal rather than a constant.
        _s, (_f, _u, metrics) = rules_for(POSITIVE_MANIFEST)
        self.assertEqual(0, metrics["coverRatifiedHiddenSpans"])


class RatifiedSkipHullTests(unittest.TestCase):
    """A RATIFIED_SKIP is a HULL WITH A COUNT, not a list of intervals."""

    def _run(self, *records):
        extra = "".join(records) if records else ""
        pairs = [COVER_GAP]
        if extra:
            pairs.append((ANCHOR_OBSERVED_END, extra + ANCHOR_OBSERVED_END))
        _s, (findings, unevaluable, _m) = rules_for(variant(*pairs))
        return findings, unevaluable

    def _skip(self, first_ut, last_ut):
        return ratified_skip(5001, first_ut, last_ut)[
            :-len(ANCHOR_OBSERVED_END)]

    def test_a_hull_over_the_gap_is_unevaluable_not_covered_and_not_red(self):
        findings, unevaluable = self._run(self._skip(11200.0, 11800.0))
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(1, unevaluable[rc.UNEVAL_COVER_RATIFIED_SKIP_HULL])

    def test_a_singleton_hull_inside_the_gap_still_participates(self):
        # firstUT == lastUT. A strict overlap test says a zero-width hull
        # intersects nothing, which would red the window the skip explains.
        findings, unevaluable = self._run(self._skip(11500.0, 11500.0))
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(1, unevaluable[rc.UNEVAL_COVER_RATIFIED_SKIP_HULL])

    def test_a_hull_touching_the_gap_edge_participates(self):
        for first, last in ((9000.0, 11000.0), (12000.0, 13000.0)):
            with self.subTest(hull=(first, last)):
                findings, unevaluable = self._run(self._skip(first, last))
                self.assertEqual([], fails(findings, rc.RULE_COVER))
                self.assertEqual(1,
                                 unevaluable[rc.UNEVAL_COVER_RATIFIED_SKIP_HULL])

    def test_a_hull_elsewhere_leaves_the_gap_red(self):
        findings, unevaluable = self._run(self._skip(30000.0, 31000.0))
        self.assertEqual(1, len(fails(findings, rc.RULE_COVER)))
        self.assertNotIn(rc.UNEVAL_COVER_RATIFIED_SKIP_HULL, unevaluable)

    def test_a_hull_is_never_fed_to_the_coverage_union(self):
        # The regression this guards: feeding the hull into `covered` made a
        # WIDE bracket swallow a dark window it says nothing about. Here the hull
        # spans the whole cycle, and the window is still not COVERED - it is
        # counted as unevaluable, which is a different (and honest) answer.
        findings, unevaluable = self._run(self._skip(10000.0, 14000.0))
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(1, unevaluable[rc.UNEVAL_COVER_RATIFIED_SKIP_HULL])
        self.assertNotIn("coverBelowResolutionGaps", unevaluable)

    def test_a_truncated_skip_section_makes_the_gap_unevaluable(self):
        # An unknown number of hulls never reached the manifest, so a window one
        # of them would have explained is indistinguishable from a real gap.
        findings, unevaluable = self._run(
            truncated_record("RATIFIED_SKIP:global")[
                :-len(ANCHOR_OBSERVED_END)])
        self.assertEqual([], fails(findings, rc.RULE_COVER))
        self.assertEqual(1, unevaluable[rc.UNEVAL_COVER_SKIPS_TRUNCATED])


class OwnershipEndpointTests(unittest.TestCase):
    """RC-OWN conservation uses CLOSED-interval overlap in both directions."""

    def test_a_zero_width_ownership_span_is_satisfied_by_a_touching_dwell(self):
        # appear and disappear on ONE frame. Under a strict test the span
        # intersects nothing and the shortest real publish reds as "no draw".
        _s, (findings, _u, _m) = rules_for(variant(
            ("ut = 12000.0\n\t\t\tevent = disappear",
             "ut = 10000.0\n\t\t\tevent = disappear")))
        self.assertEqual([], fails(findings, rc.RULE_OWN))

    def test_a_zero_width_traced_dwell_is_inside_its_published_span(self):
        # The mirror direction: a one-frame TracedPath dwell at the publish
        # instant must not red as "outside every published ownership interval".
        _s, (findings, _u, _m) = rules_for(variant(
            ("openUT = 10000.0\n\t\t\tcloseUT = 12000.0",
             "openUT = 10000.0\n\t\t\tcloseUT = 10000.0")))
        own = [f for f in fails(findings, rc.RULE_OWN)
               if "ownership" in f.message]
        self.assertEqual([], own)

    def test_a_dwell_genuinely_outside_every_span_still_reds(self):
        # The endpoint relaxation must not blunt the rule itself.
        _s, (findings, _u, _m) = rules_for(variant(
            ("openUT = 14000.0\n\t\t\tcloseUT = 16000.0",
             "openUT = 16500.0\n\t\t\tcloseUT = 17000.0")))
        self.assertTrue([f for f in fails(findings, rc.RULE_OWN)
                         if "outside every" in f.message])

    def test_a_dwell_opened_in_a_gap_needs_no_publish(self):
        # Fast warp stepped over the leg into the gap after it: the leg is drawn,
        # but the head is on no leg, so there is nothing to publish.
        _s, (findings, _u, _m) = rules_for(variant(
            ("coverage = InSegment\n\t\t\tframeBody = Kerbin\n\t\t\townerIndex = 0\n"
             "\t\t\topenUT = 14000.0\n\t\t\tcloseUT = 16000.0",
             "coverage = InInteriorGap\n\t\t\tframeBody = Kerbin\n\t\t\townerIndex = 0\n"
             "\t\t\topenUT = 16500.0\n\t\t\tcloseUT = 17000.0")))
        self.assertEqual([], [f for f in fails(findings, rc.RULE_OWN)
                              if "outside every" in f.message])


class WarpHelperTests(unittest.TestCase):
    """The two shared RC-WARP primitives, so both halves ask one question."""

    def test_warp_totals_sums_every_bucket_over_a_dwell_set(self):
        a = rc.Dwell(warp={"warp1x": 3, "warp100": 1})
        b = rc.Dwell(warp={"warp1x": 2, "warpHigh": 4})
        self.assertEqual({"warp1x": 5, "warpPhys": 0, "warp100": 1,
                          "warp1000": 0, "warpHigh": 4},
                         rc._warp_totals([a, b]))
        self.assertEqual({b: 0 for b in rc.WARP_BUCKETS}, rc._warp_totals([]))

    def test_uts_inside_uses_the_closed_span_and_skips_unusable_dwells(self):
        d = rc.Dwell(open_ut=10.0, close_ut=20.0)
        broken = rc.Dwell(open_ut=float("nan"), close_ut=20.0)
        self.assertEqual(3, rc._uts_inside([d, broken], [10.0, 15.0, 20.0]))
        self.assertEqual(0, rc._uts_inside([d], [9.9, 20.1]))
        self.assertEqual(0, rc._uts_inside([], [15.0]))

    def test_the_dominant_bucket_reads_the_same_totals(self):
        d = rc.Dwell(warp={"warp1x": 1, "warp100": 9})
        self.assertEqual("warp100", rc._dominant_warp_bucket([d]))
        self.assertEqual("", rc._dominant_warp_bucket([rc.Dwell()]))


class WarpTraversalScopeTests(unittest.TestCase):
    """RC-WARP's two traversal clauses (`seamsAboveOneX`, `holdsAboveOneX`) are the
    anti-vacuity half of an ABOVE-1x claim, so they fire only when the declared list
    names an above-1x bucket (2026-09-25, D14 `warp-1x`). A 1x-only declaration
    asserts the bucket clause alone; an above-1x declaration still reds when the
    traversal evidence is missing."""

    @staticmethod
    def _snap(warp=None):
        # One 1x-only dwell spanning a transition AND a hold pair: exactly the
        # instantaneous-TimeJump lane shape (V14M) - every instant was seen, none
        # of them above 1x.
        return rc.ManifestSnapshot(
            parsed=True,
            dwells=(rc.Dwell(open_ut=100.0, close_ut=200.0,
                             warp=warp or {"warp1x": 50}),),
            transitions=(rc.Transition(ut=150.0),),
            clock_events=(rc.ClockEvent(kind=rc.CLOCK_HOLD_ENGAGE, ut=120.0),
                          rc.ClockEvent(kind=rc.CLOCK_HOLD_RELEASE, ut=180.0)))

    def _findings(self, buckets):
        ctx = rc._Ctx(self._snap(), {"gating": True, "warpBuckets": buckets})
        rc._rule_warp(ctx)
        return {f.target: f.level for f in ctx.findings if f.rule_id == rc.RULE_WARP}

    def test_a_1x_only_declaration_asserts_only_the_bucket(self):
        self.assertEqual({}, self._findings(["warp1x"]))

    def test_an_above_1x_declaration_still_reds_on_missing_traversal_evidence(self):
        found = self._findings(["warp100"])
        self.assertEqual(rc.LEVEL_FAIL, found.get("warpBuckets.warp100"))
        self.assertEqual(rc.LEVEL_FAIL, found.get("seamsAboveOneX"))
        self.assertEqual(rc.LEVEL_FAIL, found.get("holdsAboveOneX"))

    def test_a_mixed_declaration_is_an_above_1x_declaration(self):
        found = self._findings(["warp1x", "warp1000"])
        self.assertNotIn("warpBuckets.warp1x", found)
        self.assertEqual(rc.LEVEL_FAIL, found.get("seamsAboveOneX"))
        self.assertEqual(rc.LEVEL_FAIL, found.get("holdsAboveOneX"))

    def test_the_1x_bucket_clause_reds_when_no_1x_frame_was_seen(self):
        snap = self._snap(warp={"warp100": 50})
        ctx = rc._Ctx(snap, {"gating": True, "warpBuckets": ["warp1x"]})
        rc._rule_warp(ctx)
        found = {f.target: f.level for f in ctx.findings if f.rule_id == rc.RULE_WARP}
        self.assertEqual({"warpBuckets.warp1x": rc.LEVEL_FAIL}, found)


class SinglePassAndCacheTests(unittest.TestCase):
    """One rule pass per row, and the memo that makes it cheap."""

    def test_the_combined_path_facets_equal_the_standalone_facets(self):
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        standalone = rc.observed_composition_facets(snap)
        for label, expectations in (
                ("no block", {}),
                ("declared, no list key",
                 {"renderComposition": {"dwells": {"min": 1}}}),
                ("armed, no list key",
                 {"renderComposition": {"gating": True, "dwells": {"min": 1}}})):
            with self.subTest(label):
                res = rc.evaluate_render_composition(expectations, snap)
                self.assertEqual(standalone, res.observed)

    def test_a_declared_list_key_moves_only_the_findings_census(self):
        # The ONE documented difference: RC-WARP / RC-SEAM raise their list-key
        # rows only when the spec declared them, so the census counts a row the
        # row genuinely produced. Every other facet is block-independent.
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        standalone = rc.observed_composition_facets(snap)
        res = rc.evaluate_render_composition(
            {"renderComposition": {"warpBuckets": ["warpHigh"]}}, snap)
        mine = standalone[rc.RENDER_COMPOSITION_BLOCK]
        theirs = res.observed[rc.RENDER_COMPOSITION_BLOCK]
        self.assertEqual(sorted(mine), sorted(theirs))
        differing = {k for k in mine if mine[k] != theirs[k]}
        self.assertEqual({"findings"}, differing)

    def test_the_dwell_memo_returns_the_same_answer_as_the_pure_function(self):
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        ctx = rc._Ctx(snap, None)
        for unit in snap.units:
            with self.subTest(owner=unit.owner_index):
                self.assertEqual(rc._dwells_for_unit(snap, unit),
                                 ctx.dwells_for_unit(unit))
                self.assertIs(ctx.dwells_for_unit(unit),
                              ctx.dwells_for_unit(unit))
                self.assertEqual(rc._cycle_windows(snap, unit.owner_index),
                                 ctx.cycle_windows(unit.owner_index))

    def test_units_sharing_an_owner_index_do_not_share_a_memo_entry(self):
        # The memo is keyed on the unit OBJECT, not the owner index: the index is
        # not unique across hosts (Flight owner 0 and TrackingStation owner 0 are
        # different units), and attribution falls back to the unit's own MEMBER
        # set for any dwell with no ownerIndex - so an index key would hand one
        # unit the other's member-matched dwells.
        snap = rc.parse_render_manifest(fill(POSITIVE_MANIFEST))
        ctx = rc._Ctx(snap, None)
        # Owner-less units: attribution is by MEMBER set alone, so an index key
        # (both `None` here) would hand the second unit the first's dwells.
        a = rc.PlanUnit(host="Flight",
                        members=(rc.PlanMember(index=0, rec_id="recA0"),))
        b = rc.PlanUnit(host="TrackingStation",
                        members=(rc.PlanMember(index=2, rec_id="recB0"),))
        self.assertEqual({"recA0"}, {d.rec_id for d in ctx.dwells_for_unit(a)})
        self.assertEqual({"recB0"}, {d.rec_id for d in ctx.dwells_for_unit(b)})
        # ...and two units that are EQUAL by value still get their own entries,
        # which is what makes the key safe when an owner index repeats across
        # hosts and a dwell carrying no ownerIndex falls through to the member
        # set.
        c = rc.PlanUnit(host="Flight", owner_index=7,
                        members=(rc.PlanMember(index=0, rec_id="recA0"),))
        d = rc.PlanUnit(host="Flight", owner_index=7,
                        members=(rc.PlanMember(index=0, rec_id="recA0"),))
        ctx.dwells_for_unit(c)
        ctx.dwells_for_unit(d)
        self.assertIn(id(c), ctx._dwell_cache)
        self.assertIn(id(d), ctx._dwell_cache)


class UnknownTokenHelperTests(unittest.TestCase):
    """The one helper every unknown-token site routes through."""

    def _ctx(self):
        return rc._Ctx(rc.parse_render_manifest(fill(POSITIVE_MANIFEST)), None)

    def test_a_blank_token_is_absent_not_unknown(self):
        ctx = self._ctx()
        for blank in ("", None, "   "):
            with self.subTest(blank=blank):
                self.assertFalse(ctx.unknown_token("t", "thing", blank, ("a",)))
        self.assertEqual([], ctx.findings)

    def test_a_known_token_raises_nothing_and_reports_false(self):
        ctx = self._ctx()
        self.assertFalse(ctx.unknown_token("t", "thing", "a", ("a", "b")))
        self.assertEqual([], ctx.findings)

    def test_an_unknown_token_raises_one_citable_rc_unknown_fail(self):
        ctx = self._ctx()
        self.assertTrue(ctx.unknown_token("t", "thing", "z", ("a", "b"), "note"))
        self.assertEqual(1, len(ctx.findings))
        f = ctx.findings[0]
        self.assertEqual(rc.RULE_UNKNOWN, f.rule_id)
        self.assertEqual(rc.LEVEL_FAIL, f.level)
        self.assertIn("unknown thing 'z'", f.message)
        self.assertIn("['a', 'b']", f.message)
        self.assertIn("note", f.message)
        self.assertTrue(f.cited_contract)

    def test_every_converted_site_still_reds_on_its_own_token(self):
        # One mutation per converted vocabulary. The point of the sweep is that
        # the shared helper did not quietly drop a site.
        cases = {
            "seam kind": (("kind = rigid", "kind = wobbly"), "seam kind"),
            "chain phase kind": (("kind = ascent\n\t\t\t\tprovenance = recorded",
                                  "kind = mystery\n\t\t\t\tprovenance = recorded"),
                                 "phase kind"),
            "chain provenance": (("provenance = spine", "provenance = telepathy"),
                                 "chain provenance"),
            "seamSource": (("seamSource = assembler", "seamSource = vibes"),
                           "seamSource"),
            "treatment": (("treatment = TracedPath", "treatment = Sketch"),
                          "treatment"),
            "coverage": (("coverage = InSegment\n\t\t\tframeBody = Kerbin\n"
                          "\t\t\townerIndex = 0\n\t\t\topenUT = 10000.0",
                          "coverage = Elsewhere\n\t\t\tframeBody = Kerbin\n"
                          "\t\t\townerIndex = 0\n\t\t\topenUT = 10000.0"),
                         "coverage"),
            "dwell phase kind": (("phaseKind = soi-arrival", "phaseKind = wat"),
                                 "phase kind"),
            "line-branch coverage": (("coverage = Inside", "coverage = Sideways"),
                                     "render-window coverage"),
            "ownership event": (("event = appear\n\t\t}\n\t\tOWNERSHIP_CHANGE",
                                 "event = materialise\n\t\t}\n\t\tOWNERSHIP_CHANGE"),
                                "ownership event"),
            "descent phase token": (("detailS = Descent\n\t\t\tdetailD = 1700.0\n"
                                     "\t\t}\n\t\tCLOCK_EVENT\n\t\t{\n"
                                     "\t\t\tkind = hold-engage",
                                     "detailS = Falling\n\t\t\tdetailD = 1700.0\n"
                                     "\t\t}\n\t\tCLOCK_EVENT\n\t\t{\n"
                                     "\t\t\tkind = hold-engage"),
                                    "descent phase token"),
            "host": (("host = Flight", "host = Basement"), "host"),
            "exportReason": (("exportReason = verb", "exportReason = whim"),
                             "exportReason"),
        }
        for label, ((old, new), needle) in cases.items():
            with self.subTest(label):
                # FIRST occurrence, not `variant`'s unique-anchor rule: several
                # of these tokens legitimately repeat across the fixture's two
                # units, and one mutated record is enough to exercise the site.
                self.assertIn(old, POSITIVE_MANIFEST, label)
                text = POSITIVE_MANIFEST.replace(old, new, 1)
                _s, (findings, _u, _m) = rules_for(text)
                unknown = fails(findings, rc.RULE_UNKNOWN)
                self.assertTrue(
                    any(needle in f.message for f in unknown),
                    "%s: %r" % (label, [f.message for f in unknown]))


class HoldPrimitiveLedgerTests(unittest.TestCase):

    def test_a_non_finite_leg_1_recomputation_is_counted_not_skipped(self):
        # The uncounted-skip bug: leg 1 `continue`d on a non-finite recomputation
        # with no ledger entry, so a unit whose primitives could not answer the
        # clause read as a silent pass. Leg 2 always counted; now both do.
        _s, (findings, unevaluable, _m) = rules_for(
            variant(("cadenceSeconds = 4000.0\n\t\t\toverlapCadenceSeconds = 4000.0",
                     "cadenceSeconds = NaN\n\t\t\toverlapCadenceSeconds = 4000.0")))
        self.assertEqual([], fails(findings, rc.RULE_HOLD))
        # Two cycle windows through leg 1 + the one release through leg 2.
        self.assertEqual(3, unevaluable[rc.UNEVAL_HOLD_PRIMITIVES_ABSENT])


# ---------------------------------------------------------------------------
# RC-OWN and the placement mode (map icons step 6b).
# ---------------------------------------------------------------------------

ANCHOR_FIRST_DWELL_MARKER = (
    "\t\t\tcloseZ = 330.0\n\t\t\tmarkerDecision = True\n\t\t\tmarkerTracedPath = True\n"
    "\t\t\tmarkerPolyline = True\n\t\t\tmarkerIconSuppressed = False\n")


def blank_marker_dwell(icon_mode_line=""):
    """The positive fixture's first visible TracedPath dwell (pid 5001) with no marker
    drawn and no icon suppression, optionally carrying an `iconMode` line."""
    return variant((ANCHOR_FIRST_DWELL_MARKER,
                    "\t\t\tcloseZ = 330.0\n\t\t\tmarkerDecision = False\n"
                    "\t\t\tmarkerTracedPath = False\n\t\t\tmarkerPolyline = False\n"
                    "\t\t\tmarkerIconSuppressed = False\n" + icon_mode_line))


def blank_icon_warns(findings):
    return [f for f in findings
            if f.level == rc.LEVEL_WARN and f.rule_id == rc.RULE_OWN
            and "a blank icon" in f.message]


class PlacedIconOwnershipTests(unittest.TestCase):
    """A Placed ghost shows stock's icon at the record pose with no Parsek marker, so
    the RC-OWN blank-icon WARN must stand down for it, and only for it."""

    def test_a_manifest_without_the_key_keeps_the_blank_icon_warn(self):
        _s, (findings, _u, metrics) = rules_for(blank_marker_dwell())
        warns = blank_icon_warns(findings)
        self.assertEqual(1, len(warns))
        self.assertIn("pid=5001", warns[0].target)
        self.assertEqual(0, metrics["ownPlacedIconDwells"])

    def test_a_placed_dwell_is_not_a_blank_icon(self):
        s, (findings, _u, metrics) = rules_for(
            blank_marker_dwell("\t\t\ticonMode = placed\n"))
        self.assertEqual("placed", [d for d in s.dwells if d.pid == 5001][0].icon_mode)
        self.assertEqual([], blank_icon_warns(findings))
        self.assertEqual(1, metrics["ownPlacedIconDwells"])

    def test_every_other_mode_still_warns(self):
        # Mutation guard: the stand-down is the placed token alone.
        for mode in ("conic", "fallback", "hidden", "none", "Placed"):
            _s, (findings, _u, metrics) = rules_for(
                blank_marker_dwell("\t\t\ticonMode = %s\n" % mode))
            self.assertEqual(1, len(blank_icon_warns(findings)), mode)
            self.assertEqual(0, metrics["ownPlacedIconDwells"], mode)

    def test_a_drawn_marker_is_untouched_by_the_mode(self):
        _s, (findings, _u, metrics) = rules_for(variant(
            (ANCHOR_FIRST_DWELL_MARKER, ANCHOR_FIRST_DWELL_MARKER + "\t\t\ticonMode = placed\n")))
        self.assertEqual([], blank_icon_warns(findings))
        self.assertEqual(0, metrics["ownPlacedIconDwells"])

    def test_the_shipped_sample_carries_the_mode_key(self):
        # The C# sample fixture writes the default on one dwell and a token on the other.
        import os
        lib_dir = os.path.dirname(os.path.abspath(__file__))
        repo_root = os.path.dirname(os.path.dirname(lib_dir))
        path = os.path.join(repo_root, "Source", "Parsek.Tests", "Fixtures",
                            "RenderManifest", "sample-manifest.txt")
        with open(path, "r", encoding="utf-8") as fh:
            s = rc.parse_render_manifest(fh.read())
        self.assertTrue(s.parsed, s.error)
        self.assertEqual(["none"], [d.icon_mode for d in s.dwells])
        self.assertEqual(["conic"], [d.icon_mode for d in s.open_dwells])

    def test_the_placed_token_and_the_key_are_the_csharp_writers(self):
        # Cross-language: GhostIconPlacement owns the token, the manifest writes the key.
        import os
        import re
        lib_dir = os.path.dirname(os.path.abspath(__file__))
        repo_root = os.path.dirname(os.path.dirname(lib_dir))
        with open(os.path.join(repo_root, "Source", "Parsek", "Ghost",
                               "GhostIconPlacement.cs"), encoding="utf-8") as fh:
            placement = fh.read()
        declared = re.findall(r'const\s+string\s+ModeTokenPlaced\s*=\s*"([^"]+)"', placement)
        self.assertEqual([rc.ICON_MODE_PLACED], declared)
        with open(os.path.join(repo_root, "Source", "Parsek", "MapRender",
                               "RenderCompositionManifest.cs"), encoding="utf-8") as fh:
            manifest = fh.read()
        self.assertIn('n.AddValue("iconMode",', manifest)
