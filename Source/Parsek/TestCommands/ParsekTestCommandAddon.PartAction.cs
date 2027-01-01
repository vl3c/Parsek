using System;
using System.Collections.Generic;
using System.Reflection;
using KSP.UI.Screens.Flight.Dialogs;
using Parsek.Patches;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the automation-only <c>PartAction</c> verb; the contract is on
    /// <see cref="TestCommandPartAction"/>. SINGLE-PHASE: the pressed part-menu event runs
    /// synchronously (an undock or a decouple creates the new vessel inside the call).
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private struct PartActionCandidate
        {
            internal Part Part;
            internal BaseEvent Event;
            // The servo buttons press a KSPAction, not a part-menu event.
            internal BaseAction Action;
            internal string EventName;
            internal uint OtherPortId;
            internal ModuleScienceExperiment Experiment;
            // The collectall button's receiving container.
            internal ModuleScienceContainer Container;
            // The break buttons call the stock method the physics path calls.
            internal ModuleDeployablePart Deployable;
            internal ModuleWheels.ModuleWheelDamage WheelDamage;
            // The wildbluetransmit button calls the mod's own method on its laboratory.
            internal PartModule WildBlueLab;
            // The repaint button calls the paint mod's own methods.
            internal PartModule Paint;
            // The deploylimit button sets the slider's own field.
            internal ModuleAnimateGeneric Slider;
            internal ModuleResourceDrain Valve;
        }

        private static void AddMenuCandidate(List<PartActionCandidate> found, Part part, BaseEventList events, string name)
        {
            BaseEvent ev = events != null ? events[name] : null;
            if (ev != null && ev.active && ev.guiActive)
                found.Add(new PartActionCandidate { Part = part, Event = ev, EventName = name });
        }

        private void PartActionImpl(ParsedCommand cmd)
        {
            string actArg = ArgOrNull(cmd, TestCommandPartAction.ButtonKey);
            string reason = TestCommandPartAction.ParseButton(actArg, out PartActionKind kind);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg ?? string.Empty}");
                return;
            }
            string partArg = ArgOrNull(cmd, TestCommandPartAction.PartKey);
            reason = TestCommandPartAction.ParsePart(partArg, kind, out string partName);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} part={partArg ?? string.Empty}");
                return;
            }
            string converterArg = ArgOrNull(cmd, TestCommandPartAction.ConverterKey);
            reason = TestCommandPartAction.ParseConverter(converterArg, kind, out string converterName);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} converter={converterArg ?? string.Empty}");
                return;
            }
            string experimentArg = ArgOrNull(cmd, TestCommandPartAction.ExperimentKey);
            reason = TestCommandPartAction.ParseExperiment(experimentArg, kind, out string experimentId);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} experiment={experimentArg ?? string.Empty}");
                return;
            }
            string eventArg = ArgOrNull(cmd, TestCommandPartAction.EventKey);
            reason = TestCommandPartAction.ParseEvent(eventArg, kind, out string menuEventName);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} event={eventArg ?? string.Empty}");
                return;
            }
            string allArg = ArgOrNull(cmd, TestCommandPartAction.AllKey);
            reason = TestCommandPartAction.ParseAll(allArg, kind, out bool all);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} all={allArg ?? string.Empty}");
                return;
            }
            string pidArg = ArgOrNull(cmd, TestCommandPartAction.PidKey);
            reason = TestCommandPartAction.ParsePid(pidArg, out uint pid, out bool hasPid);
            if (reason != null)
            {
                RejectPartAction(reason, $"pid={pidArg ?? string.Empty}");
                return;
            }
            string partPidArg = ArgOrNull(cmd, TestCommandPartAction.PartPidKey);
            reason = TestCommandPartAction.ParsePartPid(partPidArg, out uint partPid, out bool hasPartPid);
            if (reason != null)
            {
                RejectPartAction(reason, $"partPid={partPidArg ?? string.Empty}");
                return;
            }
            string resourceArg = ArgOrNull(cmd, TestCommandPartAction.ResourceKey);
            reason = TestCommandPartAction.ParseResource(resourceArg, kind, out string resourceName);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} resource={resourceArg ?? string.Empty}");
                return;
            }
            string amountArg = ArgOrNull(cmd, TestCommandPartAction.AmountKey);
            reason = TestCommandPartAction.ParseAmount(amountArg, kind, out double transferCap, out bool hasTransferCap);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} amount={amountArg ?? string.Empty}");
                return;
            }

            string expectSnapshotArg = ArgOrNull(cmd, TestCommandPartAction.ExpectSnapshotKey);
            string recArg = ArgOrNull(cmd, TestCommandPartAction.RecKey);
            string toleranceArg = ArgOrNull(cmd, TestCommandPartAction.ToleranceKey);
            reason = TestCommandPartAction.ParseSnapshotArgs(kind, expectSnapshotArg, recArg, toleranceArg,
                id => RecordingPaths.ValidateRecordingId(id),
                out bool expectSnapshot, out string snapshotRecId, out double snapshotTolerance);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} expectSnapshot={expectSnapshotArg ?? string.Empty} " +
                    $"rec={recArg ?? string.Empty} tolerance={toleranceArg ?? string.Empty}");
                return;
            }

            Vessel v = hasPid ? FindLiveVesselByPid(pid) : FlightGlobals.ActiveVessel;
            bool ghost = v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId);
            reason = TestCommandPartAction.DecideVessel(hasPid, v != null, ghost, v != null && v.loaded);
            if (reason != null)
            {
                RejectPartAction(reason, hasPid ? $"pid={pidArg}" : "target=active");
                return;
            }

            // The recording whose end snapshot an inspect compares with, resolved before
            // anything is read (ReadVesselResources' resolution: committed recording by id,
            // its VesselSnapshot).
            List<TestCommandPartAction.LabSnapshotPart> snapshotParts = null;
            if (expectSnapshot)
            {
                Recording snapRec = RecordingStore.TryFindCommittedRecordingById(snapshotRecId);
                if (snapRec == null)
                {
                    RejectPartAction(TestCommandPartAction.UnknownRecordingReason,
                        $"button={actArg} rec={snapshotRecId}");
                    return;
                }
                snapshotParts = TestCommandPartAction.ParseSnapshotParts(snapRec.VesselSnapshot);
            }

            int namedParts = 0;
            int matchingConverters = 0, matchingExperiments = 0;
            int experimentModules = 0;
            int radiatorModules = 0;
            int engineModules = 0;
            int parachuteModules = 0;
            int resourceParts = 0;
            int servoModules = 0;
            int rotorModules = 0;
            int breakModules = 0;
            int containerModules = 0;
            bool breakKind = TestCommandPartAction.IsBreakKind(kind);
            bool collectKind = kind == PartActionKind.CollectAll;
            bool takeAllKind = kind == PartActionKind.TakeAll;
            bool transferKind = TestCommandPartAction.IsTransferKind(kind);
            bool servoKind = TestCommandPartAction.IsServoKind(kind);
            bool rotorKind = TestCommandPartAction.IsRotorKind(kind);
            string servoActionName = TestCommandPartAction.ServoActionNameFor(kind);
            bool radiatorKind = TestCommandPartAction.IsRadiatorKind(kind);
            bool engineKind = TestCommandPartAction.IsEngineKind(kind);
            bool parachuteKind = TestCommandPartAction.IsParachuteKind(kind);
            var found = new List<PartActionCandidate>();
            string[] eventNames = TestCommandPartAction.EventNamesFor(kind);
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                if (hasPartPid && p.persistentId != partPid) continue;
                string runtimeName = p.partInfo != null ? p.partInfo.name : p.name;
                if (partName != null && !string.Equals(runtimeName, partName, StringComparison.Ordinal))
                    continue;
                namedParts++;
                if (transferKind)
                {
                    // Only a named part that can hold the resource is a destination.
                    if (p.Resources == null || p.Resources.Get(resourceName) == null) continue;
                    resourceParts++;
                    found.Add(new PartActionCandidate
                    {
                        Part = p, EventName = TestCommandPartAction.TransferEventName,
                    });
                    continue;
                }
                if (TestCommandPartAction.IsWholePartKind(kind))
                {
                    found.Add(new PartActionCandidate
                    {
                        Part = p,
                        EventName = kind == PartActionKind.Explode
                            ? TestCommandPartAction.ExplodeEventName : string.Empty,
                    });
                    continue;
                }
                if (kind == PartActionKind.Menu)
                {
                    // A mod may add its button to the part's own list rather than a module's.
                    AddMenuCandidate(found, p, p.Events, menuEventName);
                    for (int m = 0; m < p.Modules.Count; m++)
                        if (p.Modules[m] != null)
                            AddMenuCandidate(found, p, p.Modules[m].Events, menuEventName);
                    continue;
                }
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (kind == PartActionKind.Repaint)
                    {
                        if (RepaintPress.IsPaintModule(module))
                            found.Add(new PartActionCandidate { Part = p, Paint = module, EventName = RepaintPress.EventName });
                        continue;
                    }
                    if (kind == PartActionKind.DeployLimit)
                    {
                        if (module is ModuleAnimateGeneric slider && slider.allowDeployLimit)
                            found.Add(new PartActionCandidate { Part = p, Slider = slider, EventName = DeployLimitPress.EventName });
                        continue;
                    }
                    if (kind == PartActionKind.DrainValve)
                    {
                        if (module is ModuleResourceDrain valve && valve.resourcesAvailable?.Count > 0)
                            found.Add(new PartActionCandidate { Part = p, Valve = valve, EventName = DrainValvePress.EventName });
                        continue;
                    }
                    if (kind == PartActionKind.LabProcess)
                    {
                        if (!(module is ModuleScienceExperiment exp)) continue;
                        experimentModules++;
                        if (exp.GetScienceCount() > 0)
                            found.Add(new PartActionCandidate
                            {
                                Part = p, Experiment = exp,
                                EventName = TestCommandPartAction.LabProcessDialogEventName,
                            });
                        continue;
                    }
                    if (kind == PartActionKind.TakeData)
                    {
                        // Only an experiment holding data whose EVA "Take Data" is live; the
                        // event is unfocused-only (guiActive false), so guiActive is not read.
                        if (!(module is ModuleScienceExperiment exp)) continue;
                        experimentModules++;
                        BaseEvent take = module.Events != null
                            ? module.Events[TestCommandPartAction.TakeDataEventName] : null;
                        if (exp.GetScienceCount() > 0 && take != null && take.active)
                            found.Add(new PartActionCandidate
                            {
                                Part = p, Experiment = exp, Event = take,
                                EventName = TestCommandPartAction.TakeDataEventName,
                            });
                        continue;
                    }
                    if (kind == PartActionKind.WildBlueTransmit)
                    {
                        if (WildBlueCompat.TryReadLaboratory(module, out _, out _))
                            found.Add(new PartActionCandidate
                            {
                                Part = p, WildBlueLab = module,
                                EventName = WildBlueCompat.LaboratoryTransmitMethod,
                            });
                        continue;
                    }
                    if (collectKind)
                    {
                        // Only a science container's own "Collect All" action.
                        if (!(module is ModuleScienceContainer container)) continue;
                        containerModules++;
                        BaseAction collect = module.Actions != null
                            ? module.Actions[TestCommandPartAction.CollectAllActionName] : null;
                        if (collect != null)
                            found.Add(new PartActionCandidate
                            {
                                Part = p, Container = container, Action = collect,
                                EventName = TestCommandPartAction.CollectAllActionName,
                            });
                        continue;
                    }
                    if (takeAllKind)
                    {
                        // Only a science container's own EVA "Take Data", refreshed as opening
                        // its part menu refreshes it (an experiment on the part that gained or
                        // lost data does not); unfocused-only, so guiActive is not read.
                        if (!(module is ModuleScienceContainer source)) continue;
                        containerModules++;
                        RefreshScienceContainerMenu(source);
                        BaseEvent takeAll = module.Events != null
                            ? module.Events[TestCommandPartAction.TakeDataEventName] : null;
                        if (takeAll != null && takeAll.active)
                            found.Add(new PartActionCandidate
                            {
                                Part = p, Container = source, Event = takeAll,
                                EventName = TestCommandPartAction.TakeDataEventName,
                            });
                        continue;
                    }
                    if (servoKind)
                    {
                        // Only a hinge's / rotation servo's own Maximum / Minimum Angle action:
                        // the action an action group bound to it fires.
                        if (!TestCommandPartAction.IsServoModuleName(module.moduleName)) continue;
                        servoModules++;
                        BaseAction act = module.Actions != null ? module.Actions[servoActionName] : null;
                        if (act != null && act.active)
                            found.Add(new PartActionCandidate
                            {
                                Part = p, Action = act, EventName = servoActionName,
                            });
                        continue;
                    }
                    if (rotorKind)
                    {
                        // Only a rotor's own Engage / Disengage Motor action (BaseServo's
                        // MotorOnAction / MotorOffAction): the action an action group fires.
                        if (!TestCommandPartAction.IsRotorModuleName(module.moduleName)) continue;
                        rotorModules++;
                        BaseAction act = module.Actions != null ? module.Actions[servoActionName] : null;
                        if (act != null && act.active)
                            found.Add(new PartActionCandidate
                            {
                                Part = p, Action = act, EventName = servoActionName,
                            });
                        continue;
                    }
                    if (breakKind)
                    {
                        // Only the module the physics path breaks, not yet broken.
                        if (kind == PartActionKind.BreakPanel)
                        {
                            if (!(module is ModuleDeployablePart dp)) continue;
                            breakModules++;
                            if (TestCommandPartAction.IsBreakCandidate(kind, dp.deployState.ToString(), false))
                                found.Add(new PartActionCandidate
                                {
                                    Part = p, Deployable = dp,
                                    EventName = TestCommandPartAction.BreakPanelEventName,
                                });
                        }
                        else
                        {
                            if (!(module is ModuleWheels.ModuleWheelDamage wd)) continue;
                            breakModules++;
                            if (TestCommandPartAction.IsBreakCandidate(kind, null, wd.isDamaged))
                                found.Add(new PartActionCandidate
                                {
                                    Part = p, WheelDamage = wd,
                                    EventName = TestCommandPartAction.BreakWheelEventName,
                                });
                        }
                        continue;
                    }
                    if (TestCommandPartAction.IsDeployKind(kind))
                    {
                        // Only the deploy families, each through its own stock event, and a
                        // one-event toggle only from the opposite end.
                        TestCommandPartAction.DeployButtonFamily family =
                            ResolveDeployButtonFamily(p, m, module, out bool? retractedNow);
                        string deployEvent = TestCommandPartAction.DeployButtonEventName(kind, family, retractedNow);
                        if (deployEvent == null || module.Events == null) continue;
                        BaseEvent dev = module.Events[deployEvent];
                        if (dev == null || !dev.active || !dev.guiActive) continue;
                        found.Add(new PartActionCandidate { Part = p, Event = dev, EventName = deployEvent });
                        continue;
                    }
                    if (radiatorKind)
                    {
                        // Only the radiator module's Activate / Shutdown: other modules on
                        // the part may carry an event of the same name.
                        if (!(module is ModuleActiveRadiator)) continue;
                        radiatorModules++;
                    }
                    if (engineKind)
                    {
                        // Only the engine module's "Activate Engine" (ModuleEnginesFX derives
                        // from ModuleEngines): a radiator on the part has an Activate too.
                        if (!(module is ModuleEngines)) continue;
                        engineModules++;
                    }
                    if (parachuteKind)
                    {
                        // Only the parachute module's "Deploy Chute": stock's, or RealChute's
                        // on a part that mod converted.
                        if (!(module is ModuleParachute)
                            && !RealChuteLiveRead.IsRealChuteModuleType(module.GetType())) continue;
                        parachuteModules++;
                    }
                    if (converterName != null)
                    {
                        if (!(module is BaseConverter bc)
                            || !string.Equals(bc.ConverterName, converterName, StringComparison.Ordinal))
                            continue;
                        matchingConverters++;
                    }
                    if (experimentId != null)
                    {
                        if (!(module is ModuleScienceExperiment named)
                            || !string.Equals(named.experimentID, experimentId, StringComparison.Ordinal))
                            continue;
                        matchingExperiments++;
                    }
                    if (module.Events == null) continue;
                    for (int e = 0; e < eventNames.Length; e++)
                    {
                        BaseEvent ev = module.Events[eventNames[e]];
                        if (ev == null || !ev.active || !ev.guiActive) continue;
                        uint other = 0;
                        if (kind == PartActionKind.Undock && module is ModuleDockingNode node
                            && node.otherNode != null && node.otherNode.part != null)
                            other = node.otherNode.part.flightID;
                        found.Add(new PartActionCandidate
                        {
                            Part = p, Event = ev, EventName = eventNames[e], OtherPortId = other,
                        });
                        break;
                    }
                }
            }

            var candidates = found;
            if (kind == PartActionKind.Undock)
            {
                var ports = new List<KeyValuePair<uint, uint>>(found.Count);
                for (int i = 0; i < found.Count; i++)
                    ports.Add(new KeyValuePair<uint, uint>(found[i].Part.flightID, found[i].OtherPortId));
                candidates = new List<PartActionCandidate>();
                foreach (int k in TestCommandPartAction.FoldUndockPairs(ports)) candidates.Add(found[k]);
            }

            int typedModules = radiatorKind ? radiatorModules : engineKind ? engineModules : parachuteKind ? parachuteModules : transferKind ? resourceParts : servoKind ? servoModules : rotorKind ? rotorModules : breakKind ? breakModules : collectKind || takeAllKind ? containerModules : -1;
            reason = TestCommandPartAction.DecideExperiment(experimentId, namedParts, matchingExperiments)
                ?? TestCommandPartAction.DecideCandidates(kind, partName, namedParts, converterName,
                matchingConverters, experimentModules, typedModules,
                candidates.Count, all);
            if (reason != null)
            {
                RejectPartAction(reason, $"button={actArg} pid={v.persistentId} part={partName ?? "<any>"} " +
                    $"converter={converterName ?? string.Empty} all={all} namedParts={namedParts} " +
                    $"matchingConverters={matchingConverters} experimentModules={experimentModules} " +
                    $"radiatorModules={radiatorModules} engineModules={engineModules} " +
                    $"parachuteModules={parachuteModules} resourceParts={resourceParts} servoModules={servoModules} rotorModules={rotorModules} " +
                    $"breakModules={breakModules} containerModules={containerModules} " +
                    $"partPid={(hasPartPid ? partPid.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)} " +
                    $"candidates={candidates.Count}");
                return;
            }

            PartActionCandidate first = candidates[0];
            string cPartName = first.Part.partInfo != null ? first.Part.partInfo.name : first.Part.name;
            uint cPartId = first.Part.flightID;
            uint vesselPid = v.persistentId;

            if (kind == PartActionKind.LabProcess)
            {
                Vessel activeNow = FlightGlobals.ActiveVessel;
                reason = TestCommandPartAction.DecideLabTarget(activeNow != null && activeNow == v);
                if (reason != null)
                {
                    RejectPartAction(reason, $"button={actArg} pid={vesselPid} part='{cPartName}' " +
                        $"activePid={(activeNow != null ? activeNow.persistentId : 0u)}");
                    return;
                }
            }

            // The science buttons: the receiving container (the EVA kerbal's own for takedata and
            // takeall, the pressed one for collectall) is counted around the press.
            ModuleScienceContainer receiver = null;
            int receiverBefore = 0;
            if (kind == PartActionKind.TakeData || takeAllKind)
            {
                Vessel activeNow = FlightGlobals.ActiveVessel;
                bool activeIsEva = activeNow != null && activeNow.isEVA;
                // A container hands its data over with no confirm dialog, whatever it holds.
                bool rerunnable = takeAllKind || first.Experiment.rerunnable;
                reason = TestCommandPartAction.DecideTakeData(activeIsEva, rerunnable,
                    GameSettings.SCIENCE_EXPERIMENT_SHOW_TRANSFER_WARNING);
                receiver = activeIsEva ? activeNow.FindPartModuleImplementing<ModuleScienceContainer>() : null;
                if (reason == null && receiver == null) reason = TestCommandPartAction.TakeDataNotEvaReason;
                if (reason != null)
                {
                    RejectPartAction(reason, $"button={actArg} pid={vesselPid} part='{cPartName}' " +
                        $"activePid={(activeNow != null ? activeNow.persistentId : 0u)} " +
                        $"activeIsEva={activeIsEva} rerunnable={rerunnable} " +
                        $"receiver={(receiver != null)}");
                    return;
                }
                receiverBefore = receiver.GetScienceCount();
            }
            else if (collectKind)
            {
                Vessel activeNow = FlightGlobals.ActiveVessel;
                reason = TestCommandPartAction.DecideCollectTarget(activeNow != null && activeNow == v);
                if (reason != null)
                {
                    RejectPartAction(reason, $"button={actArg} pid={vesselPid} part='{cPartName}' " +
                        $"activePid={(activeNow != null ? activeNow.persistentId : 0u)}");
                    return;
                }
                receiver = first.Container;
                receiverBefore = receiver.GetScienceCount();
            }

            // The transfer is planned before anything changes, so a plan that moves nothing is a
            // refusal with no side effects.
            var transferSources = new List<PartResource>();
            double[] transferTakes = null;
            double transferMoved = 0.0;
            double destBefore = 0.0, destMax = 0.0;
            if (transferKind)
            {
                PartResource dest = first.Part.Resources.Get(resourceName);
                destBefore = dest.amount;
                destMax = dest.maxAmount;
                var amounts = new List<double>();
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null || p == first.Part || p.Resources == null) continue;
                    PartResource r = p.Resources.Get(resourceName);
                    if (r == null || !(r.amount > 0.0)) continue;
                    transferSources.Add(r);
                    amounts.Add(r.amount);
                }
                transferTakes = TestCommandPartAction.PlanTransfer(
                    TestCommandPartAction.CapTransferRoom(destMax - destBefore, hasTransferCap, transferCap),
                    amounts, out transferMoved);
                reason = TestCommandPartAction.DecideTransfer(transferMoved);
                if (reason != null)
                {
                    RejectPartAction(reason, $"button={actArg} pid={vesselPid} part='{cPartName}' " +
                        $"resource={resourceName} destAmount={destBefore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)} " +
                        $"destMax={destMax.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)} " +
                        $"sources={transferSources.Count}" +
                        TestCommandPartAction.FormatTransferCapTail(hasTransferCap, transferCap));
                    return;
                }
            }

            List<uint> before = ReadLivePids();
            string eventName = first.EventName;
            int pressed = 0;
            var labRoutes = new List<TestCommandPartAction.LabProcessRoute>();
            var labValues = new List<float>();
            for (int k = 0; k < candidates.Count; k++)
            {
                PartActionCandidate c = candidates[k];
                string pressEvent = c.EventName;
                try
                {
                    if (kind == PartActionKind.LabProcess)
                    {
                        string labReason = PressLabProcess(c, v, pressed, candidates.Count,
                            out TestCommandPartAction.LabProcessRoute labRoute, out float labValue,
                            out string labDetail);
                        if (labReason != null)
                        {
                            string verdict = TestCommandPartAction.DecideLabRefusalVerdict(labReason, pressed,
                                out string answerReason);
                            if (verdict == "REJECTED")
                            {
                                RejectPartAction(labReason, labDetail);
                                return;
                            }
                            // An all=true walk stopped after earlier presses already sent.
                            ParsekLog.Error(Tag, "partaction error reason=" + answerReason
                                + " cause=" + labReason + " " + labDetail);
                            SetExecResult("ERROR", null, answerReason);
                            return;
                        }
                        labRoutes.Add(labRoute);
                        labValues.Add(labValue);
                    }
                    else if (kind == PartActionKind.Explode)
                        // Stock's crash path on the part itself: FX, then Die().
                        c.Part.explode();
                    else if (c.Paint != null)
                        RepaintPress.Press(c.Paint);
                    else if (c.Slider != null)
                        DeployLimitPress.Press(c.Part, c.Slider);
                    else if (c.Valve != null)
                        DrainValvePress.Press(c.Part, c.Valve);
                    else if (c.Deployable != null)
                        // The over-speed / impact break: stock flings the subtree off itself.
                        c.Deployable.breakPanels();
                    else if (c.WheelDamage != null)
                        // The over-stress / hard-landing break: SetDamaged(true).
                        c.WheelDamage.DamageWheel();
                    else if (c.WildBlueLab != null)
                        WildBlueCompat.TransmitLaboratory(c.WildBlueLab);
                    else if (transferKind)
                    {
                        // What each source gives, the destination gains: the amounts move as
                        // stock's transfer moves them, so the vessel total is unchanged.
                        PartResource dest = c.Part.Resources.Get(resourceName);
                        for (int i = 0; i < transferSources.Count; i++)
                        {
                            double take = transferTakes[i];
                            if (!(take > 0.0)) continue;
                            transferSources[i].amount -= take;
                            dest.amount += take;
                        }
                    }
                    else if (c.Action != null)
                    {
                        // The servo's own KSPAction, as an action group bound to it fires it.
                        c.Action.Invoke(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate));
                        if (kind == PartActionKind.RotorOn)
                            RaiseRotorTorqueIfZero(c.Part, kind, actArg, vesselPid);
                    }
                    else if (c.Event != null)
                        // The part-menu button's own handler, as the PAW invokes it.
                        c.Event.Invoke();
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException && ex.InnerException != null
                        ? ex.InnerException : ex;
                    string pName = c.Part != null && c.Part.partInfo != null ? c.Part.partInfo.name : cPartName;
                    uint pId = c.Part != null ? c.Part.flightID : 0u;
                    ParsekLog.Error(Tag, "partaction error reason=" + TestCommandPartAction.EventThrewReason
                        + $" button={actArg} pid={vesselPid} part='{pName}' partId={pId} event={pressEvent} " +
                        TestCommandPartAction.FormatPressProgress(pressed, candidates.Count) +
                        $" {inner.GetType().Name}: {inner.Message}");
                    SetExecResult("ERROR", null, TestCommandPartAction.EventThrewReason);
                    return;
                }
                if (k == 0) eventName = pressEvent;
                pressed++;
            }
            int receiverAfter = receiver != null ? receiver.GetScienceCount() : 0;
            if (receiver != null)
            {
                string movedReason = TestCommandPartAction.DecideScienceMoved(receiverBefore, receiverAfter);
                if (movedReason != null)
                {
                    ParsekLog.Error(Tag, "partaction error reason=" + movedReason
                        + $" button={actArg} pid={vesselPid} part='{cPartName}' partId={cPartId} event={eventName}"
                        + TestCommandPartAction.FormatScienceTail(receiverBefore, receiverAfter));
                    SetExecResult("ERROR", null, movedReason);
                    return;
                }
            }
            List<uint> after = ReadLivePids();
            List<uint> created = TestCommandPartAction.NewVesselPids(before, after);
            uint newPid = created.Count > 0 ? created[0] : 0u;
            Vessel nv = newPid != 0 ? FindLiveVesselByPid(newPid) : null;
            Vessel active = FlightGlobals.ActiveVessel;
            uint activePid = active != null ? active.persistentId : 0u;
            string activeName = active != null ? active.vesselName : null;

            string state;
            if (kind == PartActionKind.Explode)
            {
                // The part is destroyed; there is no module state to read.
                state = string.Empty;
            }
            else if (all)
            {
                // One entry per acted-on part; candidates are collected in vessel part order.
                var perPart = new List<KeyValuePair<uint, IList<PartActionModuleReading>>>();
                var seenParts = new HashSet<uint>();
                for (int k = 0; k < candidates.Count; k++)
                {
                    Part part = candidates[k].Part;
                    if (part == null || !seenParts.Add(part.flightID)) continue;
                    perPart.Add(new KeyValuePair<uint, IList<PartActionModuleReading>>(
                        part.flightID, ReadPartActionState(part, breakKind)));
                }
                state = TestCommandPartAction.FormatAllState(perPart);
            }
            else
            {
                state = TestCommandPartAction.FormatState(ReadPartActionState(first.Part, breakKind));
            }

            // A packed (on-rails) vessel is pressed like an unpacked one: still loaded, so its
            // modules and events exist, exactly as for a player's PAW click in rails warp.
            var warp = new PartActionWarpContext(v.packed, SafeCurrentWarpRateIndex(),
                SafeCurrentWarpRate(), SafeUniversalTime());
            string appliedLine = TestCommandPartAction.FormatAppliedLine(kind, vesselPid, cPartName, cPartId,
                eventName, newPid, nv != null ? nv.vesselName : null, before.Count, after.Count,
                activePid, activeName, converterName, state, pressed, warp);
            List<KeyValuePair<string, string>> payload = TestCommandPartAction.BuildOkPayload(kind, vesselPid,
                cPartName, cPartId, eventName, newPid, nv != null ? nv.vesselName : null, before.Count,
                after.Count, activePid, activeName, converterName, state, pressed, warp);
            if (kind == PartActionKind.LabProcess)
            {
                appliedLine += TestCommandPartAction.FormatLabTail(labRoutes, labValues);
                payload.AddRange(TestCommandPartAction.LabPayloadFields(labRoutes, labValues));
            }
            else if (transferKind)
            {
                double destAfter = first.Part.Resources.Get(resourceName).amount;
                int sourceCount = 0;
                for (int i = 0; i < transferTakes.Length; i++)
                    if (transferTakes[i] > 0.0) sourceCount++;
                appliedLine += TestCommandPartAction.FormatTransferTail(resourceName, transferMoved,
                    sourceCount, destBefore, destAfter, destMax)
                    + TestCommandPartAction.FormatTransferCapTail(hasTransferCap, transferCap);
                payload.AddRange(TestCommandPartAction.TransferPayloadFields(resourceName, transferMoved,
                    sourceCount, destBefore, destAfter, destMax));
            }
            else if (receiver != null)
            {
                appliedLine += TestCommandPartAction.FormatScienceTail(receiverBefore, receiverAfter);
                payload.AddRange(TestCommandPartAction.SciencePayloadFields(receiverBefore, receiverAfter));
            }
            else if (kind == PartActionKind.Inspect)
            {
                string snapshotToken = TestCommandPartAction.SnapshotNotAskedToken;
                var snapshotMismatches = new List<string>();
                if (expectSnapshot)
                    snapshotToken = CompareInspectedLabsWithSnapshot(v, candidates, all, snapshotRecId,
                        snapshotParts, snapshotTolerance, snapshotMismatches);
                appliedLine += TestCommandPartAction.FormatSnapshotTail(snapshotToken);
                payload.AddRange(TestCommandPartAction.SnapshotPayloadFields(snapshotToken, snapshotMismatches));
            }
            ParsekLog.Info(Tag, appliedLine);
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// The inspect <c>expectSnapshot=true</c> comparison: every inspected part (the first
        /// alone without <c>all=true</c>) against the recording's end snapshot, one
        /// <c>partaction snapshot</c> line per mapping and field, then one summary line.
        /// Returns the folded <c>snapshotMatch</c> token.
        /// </summary>
        private string CompareInspectedLabsWithSnapshot(Vessel v, List<PartActionCandidate> candidates,
            bool all, string recId, List<TestCommandPartAction.LabSnapshotPart> snapshotParts,
            double tolerance, List<string> mismatches)
        {
            var tokens = new List<string>();
            int compared = 0;
            int count = all ? candidates.Count : Math.Min(1, candidates.Count);
            for (int k = 0; k < count; k++)
            {
                Part p = candidates[k].Part;
                if (p == null) continue;
                ModuleScienceLab lab = p.FindModuleImplementing<ModuleScienceLab>();
                var live = new TestCommandPartAction.LiveLabReading
                {
                    PartId = p.flightID,
                    PersistentId = p.persistentId,
                    Name = p.partInfo != null ? p.partInfo.name : p.name,
                    Index = v.parts.IndexOf(p),
                    PartCount = v.parts.Count,
                    HasLab = lab != null,
                    DataStored = lab != null ? lab.dataStored : 0f,
                    StoredScience = lab != null ? lab.storedScience : 0f,
                    Experiments = lab != null ? lab.ExperimentData : null,
                };
                TestCommandPartAction.LabSnapshotOutcome o =
                    TestCommandPartAction.EvaluateLabSnapshot(recId, live, snapshotParts, tolerance);
                foreach (string line in o.Lines) ParsekLog.Info(Tag, line);
                mismatches.AddRange(o.Mismatches);
                tokens.Add(o.Token);
                if (o.Token != TestCommandPartAction.SnapshotNotAskedToken) compared++;
            }
            string token = TestCommandPartAction.FoldSnapshotTokens(tokens);
            string summary = $"partaction snapshot complete rec={recId} parts={count} compared={compared} " +
                $"snapshotParts={(snapshotParts != null ? snapshotParts.Count : 0)} " +
                $"tolerance={tolerance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"snapshotMatch={token} mismatches='{string.Join(",", mismatches.ToArray())}'";
            if (token == "false") ParsekLog.Warn(Tag, summary);
            else ParsekLog.Info(Tag, summary);
            return token;
        }

        /// <summary>
        /// The results dialog's "process in lab" for one experiment module (contract on
        /// <see cref="TestCommandPartAction"/>): the dialog's current page for this part and
        /// this datum, else the page the experiment's own <c>ReviewDataEvent</c> opens; then
        /// the page's <c>UpdatePageLabValue()</c> (stock writes <c>labValue</c> only in
        /// <c>ExperimentsResultDialog.SetPage</c>, so a datum loaded from a save, or a page shown
        /// with no lab aboard, holds 0), the value and lab-search gates, and only then the
        /// page's <c>OnSendToLab</c>. Returns null after the send, or the refusal reason with
        /// its log detail; a refusal closes whatever the press opened.
        /// </summary>
        private static string PressLabProcess(PartActionCandidate c, Vessel v, int succeeded, int candidateCount,
            out TestCommandPartAction.LabProcessRoute route, out float labValue, out string detail)
        {
            labValue = 0f;
            detail = string.Empty;
            string partName = c.Part.partInfo != null ? c.Part.partInfo.name : c.Part.name;
            ScienceData[] data = c.Experiment.GetData();
            ScienceData datum = data != null && data.Length > 0 ? data[0] : null;
            string subject = datum != null ? datum.subjectID : null;

            ExperimentsResultDialog dialog = ExperimentsResultDialog.Instance;
            ExperimentResultDialogPage page = dialog != null ? dialog.currentPage : null;
            bool dialogBefore = dialog != null;
            int pagesBefore = dialog != null && dialog.pages != null ? dialog.pages.Count : 0;
            route = TestCommandPartAction.DecideLabRoute(LabPageIsFor(page, c.Part, datum));
            if (route == TestCommandPartAction.LabProcessRoute.Review)
            {
                // The experiment's "Review Data" PAW button: ExperimentsResultDialog.DisplayResult
                // opens (or re-points) the dialog synchronously and SetPage makes the page current.
                c.Experiment.ReviewDataEvent();
                dialog = ExperimentsResultDialog.Instance;
                page = dialog != null ? dialog.currentPage : null;
            }
            int pagesAfter = dialog != null && dialog.pages != null ? dialog.pages.Count : 0;
            TestCommandPartAction.LabDialogCleanup cleanup =
                TestCommandPartAction.DecideLabCleanup(route, dialogBefore, pagesBefore, pagesAfter);

            string reason = null;
            string labError = null;
            if (route == TestCommandPartAction.LabProcessRoute.Review)
                reason = TestCommandPartAction.DecideLabPageAfterReview(LabPageIsFor(page, c.Part, datum));
            if (reason == null)
            {
                labValue = page.UpdatePageLabValue();
                reason = TestCommandPartAction.DecideLabValue(labValue);
            }
            if (reason == null)
            {
                // Stock's own search, the one sendDataToLab runs: it reads labValue for the
                // space check, so it runs after the value is written.
                var search = new ScienceLabSearch(v, page.pageData);
                if (!search.NextLabForDataFound)
                    labError = search.Error + ":labs=" + search.LabsTotal + ",manned=" + search.LabsManned
                        + ",space=" + search.LabsWithSpace + ",notResearched=" + search.LabsNotResearched
                        + ",idle=" + search.LabsNotProcessing;
                reason = TestCommandPartAction.DecideLabSearch(search.NextLabForDataFound);
            }
            if (reason != null)
            {
                ApplyLabCleanup(cleanup, dialog, page);
                detail = TestCommandPartAction.FormatLabRefusalDetail(v.persistentId, partName, c.Part.flightID,
                    subject, route, cleanup, labValue, labError, succeeded, candidateCount);
                return reason;
            }

            // The dialog's lab button body: sendDataToLab (process into the lab the search
            // found, end the experiment), then dismissCurrentPage, which closes the dialog with
            // its last page.
            page.OnSendToLab(page.pageData);
            ExperimentsResultDialog after = ExperimentsResultDialog.Instance;
            ParsekLog.Verbose(Tag, $"partaction labprocess sent: part='{partName}' partId={c.Part.flightID} " +
                $"subject='{subject}' labRoute={TestCommandPartAction.LabRouteToken(route)} " +
                $"labValue={labValue.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"pagesLeft={(after != null && after.pages != null ? after.pages.Count : 0)}");
            return null;
        }

        /// <summary>Whether <paramref name="page"/> is <paramref name="part"/>'s results page for
        /// the module's own <paramref name="datum"/> object (see
        /// <see cref="TestCommandPartAction.LabPageMatches"/>).</summary>
        private static bool LabPageIsFor(ExperimentResultDialogPage page, Part part, ScienceData datum)
            => TestCommandPartAction.LabPageMatches(page != null, page != null && page.host == part,
                page != null && page.OnSendToLab != null,
                page != null && datum != null && ReferenceEquals(page.pageData, datum));

        /// <summary>Closes what a refused labprocess opened (<see cref="TestCommandPartAction.DecideLabCleanup"/>).</summary>
        private static void ApplyLabCleanup(TestCommandPartAction.LabDialogCleanup cleanup,
            ExperimentsResultDialog dialog, ExperimentResultDialogPage page)
        {
            if (cleanup == TestCommandPartAction.LabDialogCleanup.DismissDialog && dialog != null)
                dialog.Dismiss();
            else if (cleanup == TestCommandPartAction.LabDialogCleanup.KeepPage && page != null
                     && page.OnKeepData != null)
                page.OnKeepData(page.pageData);
        }

        /// <summary>The target part's relevant module state for <c>state=</c>, in module order.
        /// <paramref name="includeBreakState"/> (the break buttons only) adds each deployable's
        /// <c>deployState</c> and each wheel's damage flag, so no other button's state string
        /// changes.</summary>
        private static List<PartActionModuleReading> ReadPartActionState(Part part, bool includeBreakState = false)
        {
            var readings = new List<PartActionModuleReading>();
            if (part == null || part.Modules == null) return readings;
            for (int m = 0; m < part.Modules.Count; m++)
            {
                PartModule module = part.Modules[m];
                if (module is BaseConverter bc)
                {
                    readings.Add(PartActionModuleReading.Converter(bc.ConverterName, bc.IsActivated));
                    if (WildBlueCompat.TryReadLaboratory(bc, out float waiting, out double cycleStart))
                        readings.Add(PartActionModuleReading.WildBlueLab(waiting, cycleStart));
                }
                else if (module is ModuleScienceLab lab)
                    readings.Add(PartActionModuleReading.Lab(lab.storedScience, lab.dataStored));
                else if (module is ModuleScienceExperiment exp)
                    readings.Add(PartActionModuleReading.Experiment(exp.GetScienceCount()));
                else if (module is ModuleAnimationGroup anim)
                    readings.Add(PartActionModuleReading.AnimationGroup(anim.isDeployed));
                else if (module is ModuleActiveRadiator rad)
                    readings.Add(PartActionModuleReading.Radiator(rad.IsCooling));
                else if (module is ModuleEngines eng)
                    readings.Add(PartActionModuleReading.Engine(eng.EngineIgnited));
                else if (module is ModuleParachute chute)
                    readings.Add(PartActionModuleReading.Chute(chute.deploymentState.ToString()));
                else if (module != null && RealChuteLiveRead.IsRealChuteModuleType(module.GetType()))
                {
                    var canopies = new List<string>();
                    RealChuteLiveRead.TryReadCanopyStates(module, canopies, out _);
                    foreach (string canopy in canopies)
                        readings.Add(PartActionModuleReading.Chute(canopy));
                }
                else if (TestCommandPartAction.IsServoModuleName(module?.moduleName)
                    && module.Fields != null && module.Fields["targetAngle"] != null
                    && module.Fields["targetAngle"].GetValue(module) is float target)
                    readings.Add(PartActionModuleReading.Servo(target));
                else if (TestCommandPartAction.IsRotorModuleName(module?.moduleName)
                    && module.Fields != null
                    && module.Fields["servoMotorIsEngaged"] != null
                    && module.Fields["servoMotorIsEngaged"].GetValue(module) is bool engaged
                    && module.Fields["rpmLimit"] != null
                    && module.Fields["rpmLimit"].GetValue(module) is float rpmLimit)
                    readings.Add(PartActionModuleReading.Rotor(engaged, rpmLimit,
                        ReadRotorTorqueLimit(module)));
                if (!includeBreakState) continue;
                if (module is ModuleDeployablePart dep)
                    readings.Add(PartActionModuleReading.Deployable(dep.deployState.ToString()));
                else if (module is ModuleWheels.ModuleWheelDamage wdm)
                    readings.Add(PartActionModuleReading.WheelDamage(wdm.isDamaged));
            }
            return readings;
        }

        /// <summary>The container's own menu refresh (<c>ModuleScienceContainer.updateModuleUI</c>,
        /// private; stock runs it from <c>onPartActionUICreate</c>, when the player opens the part
        /// menu), which sets "Take Data" live from everything the part holds. A missing method
        /// leaves the flag as it is and says so.</summary>
        private static void RefreshScienceContainerMenu(ModuleScienceContainer container)
        {
            MethodInfo refresh = typeof(ModuleScienceContainer).GetMethod("updateModuleUI",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (refresh == null)
            {
                ParsekLog.Warn(Tag, "partaction container menu not refreshed: no updateModuleUI");
                return;
            }
            refresh.Invoke(container, null);
        }

        /// <summary>The rotor's <c>servoMotorLimit</c> (percent), or NaN when the field is
        /// missing or not a float.</summary>
        private static float ReadRotorTorqueLimit(PartModule module)
        {
            BaseField f = module != null && module.Fields != null
                ? module.Fields[TestCommandPartAction.RotorTorqueFieldName] : null;
            return f != null && f.GetValue(module) is float limit ? limit : float.NaN;
        }

        /// <summary>After a <b>rotoron</b> press: stock zeroes a rotor's torque limit at every
        /// FLIGHT start, so an engaged motor would drive no torque; press the rotor's own
        /// <c>MotorPowerAction</c> (it sets the limit to 100) when the limit reads 0. One line
        /// per rotor module either way.</summary>
        private static void RaiseRotorTorqueIfZero(Part part, PartActionKind kind, string actArg, uint vesselPid)
        {
            if (part == null || part.Modules == null) return;
            string pName = part.partInfo != null ? part.partInfo.name : part.name;
            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            for (int m = 0; m < part.Modules.Count; m++)
            {
                PartModule module = part.Modules[m];
                if (!TestCommandPartAction.IsRotorModuleName(module?.moduleName)) continue;
                float before = ReadRotorTorqueLimit(module);
                if (!TestCommandPartAction.ShouldRaiseRotorTorque(kind, before))
                {
                    ParsekLog.Verbose(Tag, $"partaction rotor torque kept: button={actArg} pid={vesselPid} " +
                        $"part='{pName}' partId={part.flightID} servoMotorLimit={before.ToString("F2", ic)}");
                    continue;
                }
                BaseAction power = module.Actions != null
                    ? module.Actions[TestCommandPartAction.RotorTorqueActionName] : null;
                if (power == null)
                {
                    ParsekLog.Warn(Tag, $"partaction rotor torque not raised: button={actArg} pid={vesselPid} " +
                        $"part='{pName}' partId={part.flightID} servoMotorLimit={before.ToString("F2", ic)} " +
                        $"reason=no-{TestCommandPartAction.RotorTorqueActionName}");
                    continue;
                }
                power.Invoke(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate));
                float after = ReadRotorTorqueLimit(module);
                ParsekLog.Info(Tag, $"partaction rotor torque raised: button={actArg} pid={vesselPid} " +
                    $"part='{pName}' partId={part.flightID} action={TestCommandPartAction.RotorTorqueActionName} " +
                    $"servoMotorLimit={before.ToString("F2", ic)}->{after.ToString("F2", ic)} " +
                    "(stock zeroes a rotor's torque limit at every flight start)");
            }
        }

        private static List<uint> ReadLivePids()
        {
            var pids = new List<uint>();
            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels == null) return pids;
            for (int i = 0; i < vessels.Count; i++)
                if (vessels[i] != null && !GhostMapPresence.IsGhostOrDroneVessel(vessels[i].persistentId))
                    pids.Add(vessels[i].persistentId);
            return pids;
        }

        private void RejectPartAction(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"partaction rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }

        /// <summary>
        /// The deploy family of one module and, for the one-event toggles, whether the recorder's
        /// own classifier reads it retracted (a cargo bay through its bay classifier, a standalone
        /// ModuleAnimateGeneric through its animTime, a wheel through its stateString).
        /// </summary>
        private static TestCommandPartAction.DeployButtonFamily ResolveDeployButtonFamily(
            Part p, int moduleIndex, PartModule module, out bool? retractedNow)
        {
            retractedNow = null;
            if (module == null) return TestCommandPartAction.DeployButtonFamily.None;
            if (string.Equals(module.moduleName, "ModuleAnimationGroup", StringComparison.Ordinal))
                return TestCommandPartAction.DeployButtonFamily.AnimationGroup;
            if (string.Equals(module.moduleName, "RetractableLadder", StringComparison.Ordinal))
                return TestCommandPartAction.DeployButtonFamily.RetractableLadder;
            if (string.Equals(module.moduleName, KerBalloonModule.ModuleName, StringComparison.Ordinal))
                return TestCommandPartAction.DeployButtonFamily.KerBalloon;
            if (module is ModuleDeployablePart)
                return TestCommandPartAction.DeployButtonFamily.DeployablePart;
            if (module is ModuleWheels.ModuleWheelDeployment wheel)
            {
                FlightRecorder.ClassifyGearState(wheel.stateString, out bool isDeployed, out bool isRetracted);
                if (isDeployed || isRetracted) retractedNow = isRetracted;
                return TestCommandPartAction.DeployButtonFamily.WheelDeployment;
            }
            if (module is ModuleAnimateGeneric anim)
            {
                ModuleCargoBay bay = p.FindModuleImplementing<ModuleCargoBay>();
                if (bay != null && FlightRecorder.BayDoorIndex(p, bay) == moduleIndex)
                {
                    FlightRecorder.ClassifyCargoBayState(anim.animTime, bay.closedPosition,
                        FlightRecorder.ResolveCargoBayDeployLimitStop(anim, bay.closedPosition),
                        out bool isOpen, out bool isClosed);
                    if (isOpen || isClosed) retractedNow = isClosed;
                }
                else if (FlightRecorder.TryClassifyAnimateGenericState(anim, out bool isDeployed, out bool isRetracted)
                    && (isDeployed || isRetracted))
                {
                    retractedNow = isRetracted;
                }
                return TestCommandPartAction.DeployButtonFamily.AnimateGeneric;
            }
            return TestCommandPartAction.DeployButtonFamily.None;
        }
    }
}
