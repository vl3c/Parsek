using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The plan digest of a re-aim window entry (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE): one
    /// 64-bit FNV-1a hash over everything a window build reads besides the window index and the
    /// bodies' rails orbits, which are the same all session. That is the member's own recorded
    /// orbit segments (its arrival chain identity), every field of the mission plan and every
    /// field of the synodic schedule. Two units that hand the resolver the same inputs (the
    /// flight render's unit and a supply route's own unit for the same member) share an entry;
    /// a recording edit or another schedule for the same member id gets its own. Computed once per
    /// member per loop-unit build (<see cref="ReaimMemberKey"/>), never per read. Pure.
    /// </summary>
    internal static class ReaimWindowDigest
    {
        internal const ulong OffsetBasis = 14695981039346656037UL;
        private const ulong Prime = 1099511628211UL;

        /// <summary>Test-only: how many digests were computed (the per-read cost gate counts them;
        /// a digest belongs to a loop unit's build, never to a read). Written only here.</summary>
        internal static long ComputeCountForTesting;

        internal static ulong Compute(
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule)
        {
            ComputeCountForTesting++;
            ulong h = OffsetBasis;

            int count = memberSegments != null ? memberSegments.Count : -1;
            h = Mix(h, count);
            for (int i = 0; i < count; i++)
                h = MixSegment(h, memberSegments[i]);

            h = Mix(h, plan.Supported);
            h = Mix(h, plan.Reason);
            h = Mix(h, plan.LaunchBody);
            h = Mix(h, plan.TargetBody);
            h = Mix(h, plan.CommonAncestor);
            h = MixSegment(h, plan.ParkingOrbit);
            h = MixSegment(h, plan.HeliocentricLeg);
            h = MixSegment(h, plan.ArrivalLeg);
            h = Mix(h, plan.RecordedDepartureUT);
            h = Mix(h, plan.RecordedArrivalUT);
            h = Mix(h, plan.RecordedTransferTofSeconds);
            h = Mix(h, plan.RecordedSoiExitUT);
            h = Mix(h, plan.DepartedFromHeliocentricPark);
            h = Mix(h, plan.ArrivalRestitchEligible);
            h = Mix(h, plan.OrbitArrivalTurnEligible);
            h = Mix(h, plan.OrbitArrivalTurnDecline);
            h = Mix(h, plan.LandingTurnEligible);
            h = Mix(h, plan.LandingTurnDecline);
            h = Mix(h, plan.DepartureTurnEligible);
            h = Mix(h, plan.DepartureTurnDecline);
            h = Mix(h, plan.DepartureTurnNoRoomBeforeFirst);
            h = Mix(h, plan.DepartureTurnLaunchOffsetSeconds);
            h = Mix(h, plan.DepartureTurnHoldUT);

            // Only a landing whose windows may turn their way in carries these.
            if (plan.LandingHold.Usable)
            {
                h = Mix(h, plan.LandingHold.FirstHoldSeconds);
                h = Mix(h, plan.LandingHold.CadenceSeconds);
                h = Mix(h, plan.LandingHold.TargetDaySeconds);
                if (!plan.LandingHold.Limits.AreStock)
                    h = Mix(h, plan.LandingHold.Limits.Scale);
                if (plan.LandingHold.LandsEverySeconds > 0.0)
                {
                    h = Mix(h, plan.LandingHold.LandsEverySeconds);
                    h = Mix(h, plan.LandingHold.GroundAheadSeconds);
                    h = Mix(h, plan.LandingHold.FirstArrivalShiftSeconds);
                }
                if (plan.LandingHold.GroundTurnsByItself)
                {
                    h = Mix(h, plan.LandingHold.GroundDaySeconds);
                    h = Mix(h, plan.LandingHold.FirstArrivalShiftSeconds);
                    if (plan.LandingHold.GroundKeepsItsDirection || plan.MeetsItsMoonFirst)
                    {
                        h = Mix(h, true);
                        h = Mix(h, plan.LandingHold.GroundAheadSeconds);
                        if (plan.MeetsItsMoonFirst)
                            h = Mix(h, plan.MeetsItsMoonFirst);
                    }
                }
            }

            // Only a flight aimed from a burn round the Sun carries these, so every other digest is unchanged.
            if (plan.KeptLeg != null)
            {
                h = Mix(h, plan.KeptLeg.ExitUT);
                h = Mix(h, plan.KeptLeg.BurnUT);
                h = Mix(h, plan.KeptLeg.LeftOutSeconds);
                h = Mix(h, plan.DepartureTurnInPlace);
                h = Mix(h, plan.KeptLeg.Orbits.Count);
                for (int i = 0; i < plan.KeptLeg.Orbits.Count; i++)
                    h = MixSegment(h, plan.KeptLeg.Orbits[i]);
            }
            else if (plan.DepartureTurnInPlace)
                h = Mix(h, plan.DepartureTurnInPlace);

            for (int m = 0; plan.PassedMoons != null && m < plan.PassedMoons.Length; m++)
                h = Mix(h, plan.PassedMoons[m]);
            // Only a flight that ends at a moon of its target carries it, so every other digest is unchanged.
            if (plan.ArrivalMoon != null)
                h = Mix(h, plan.ArrivalMoon);
            if (plan.ArrivalStationPid != 0)
            {
                h = Mix(h, plan.ArrivalStationPid);
                h = Mix(h, plan.ArrivalStationAsRecorded);
            }
            if (plan.ArrivalAxis != null)
            {
                h = Mix(h, plan.ArrivalAxis.Normal.x);
                h = Mix(h, plan.ArrivalAxis.Normal.y);
                h = Mix(h, plan.ArrivalAxis.Normal.z);
            }
            if (plan.ArrivalLap != null)
                foreach (double number in plan.ArrivalLap.TellsApart)
                    h = Mix(h, number);
            if (plan.ArrivalOuterMoon != null)
                h = Mix(h, plan.ArrivalOuterMoon);
            if (plan.MoonAim != null)
                foreach (double number in plan.MoonAim.TellsApart)
                    h = Mix(h, number);
            for (int s = 0; plan.MoonStations != null && s < plan.MoonStations.Length; s++)
                h = Mix(Mix(h, plan.MoonStations[s].Pid), plan.MoonStations[s].AsRecorded);
            plan.FlightRows?.ForEachBound((id, startUT, endUT) => h = Mix(Mix(Mix(h, id), startUT), endUT));

            h = Mix(h, schedule.Valid);
            h = Mix(h, schedule.Reason);
            h = Mix(h, schedule.FirstDepartureUT);
            h = Mix(h, schedule.SynodicPeriodSeconds);
            h = Mix(h, schedule.TofSeconds);
            h = Mix(h, schedule.PhaseAnchorUT);
            h = Mix(h, schedule.CadenceSeconds);
            h = Mix(h, schedule.Prograde);
            if (plan.ParkingKeepsRecordedFlightTime)
                h = Mix(h, plan.ParkingKeepsRecordedFlightTime);
            if (schedule.Paths != null)
                foreach (double number in schedule.Paths.Terms.TellsApart)
                    h = Mix(h, number);
            // Only a moon launch carries these, so every other digest is unchanged.
            if (schedule.MoonLaunch != null)
            {
                h = Mix(h, schedule.MoonLaunch.LaunchMoon);
                h = Mix(h, schedule.MoonLaunch.TurnPeriodSeconds);
                if (schedule.MoonLaunch.Ground != null)
                    h = Mix(Mix(h, schedule.MoonLaunch.Ground.Planet), schedule.MoonLaunch.Ground.LongDay);
                LaunchStation station = schedule.MoonLaunch.Station;
                if (station != null)
                {
                    h = Mix(h, (double)station.Pid);
                    h = Mix(h, station.LateSeconds);
                    h = Mix(h, station.UndockUT);
                    h = Mix(h, station.WholeLapsOnly);
                    foreach (double number in station.Lap.TellsApart)
                        h = Mix(h, number);
                    h = Mix(h, schedule.MoonLaunch.FirstExitShiftSeconds);
                    ClimbToStation climb = schedule.MoonLaunch.Climb;
                    if (climb != null)
                        foreach (double number in new[] { climb.DaySeconds, climb.DockUT, climb.HoldUT, climb.StayCutSeconds, climb.PassEverySeconds, climb.PassLateSeconds, climb.First?.UndockUT ?? 0.0 })
                            h = Mix(h, number);
                }
                if (schedule.MoonLaunch.Orbits.OuterSeconds > 0.0)
                    h = Mix(Mix(h, schedule.MoonLaunch.Orbits.OuterSeconds), schedule.MoonLaunch.FirstExitShiftSeconds);
                h = Mix(h, schedule.MoonLaunch.CadenceSeconds);
                h = Mix(h, schedule.MoonLaunch.FirstWindowBestMinusFlownSeconds);
                h = Mix(h, plan.MoonTurnEligible);
                if (plan.MoonTurnAxis != null)
                {
                    h = Mix(h, plan.MoonTurnAxis.Normal.x);
                    h = Mix(h, plan.MoonTurnAxis.Normal.y);
                    h = Mix(h, plan.MoonTurnAxis.Normal.z);
                    if (plan.MoonTurnAxis.GroundMoon != null)
                    {
                        h = Mix(h, plan.MoonTurnAxis.GroundMoon);
                        foreach (Vector3d at in new[] { plan.MoonTurnAxis.MoonAtExit, plan.MoonTurnAxis.ShipAtExit })
                        {
                            h = Mix(h, at.x);
                            h = Mix(h, at.y);
                            h = Mix(h, at.z);
                        }
                    }
                }
                if (plan.MoonExitAim != null)
                    foreach (double value in plan.MoonExitAim.DigestValues())
                        h = Mix(h, value);
                h = Mix(h, schedule.MoonLaunch.Turns != null);
                MoonPadWait pad = schedule.MoonLaunch.Pad;
                if (pad != null)
                {
                    h = Mix(h, schedule.MoonLaunch.FirstExitShiftSeconds);
                    h = Mix(h, pad.PadDaySeconds);
                    h = Mix(h, pad.ParkPeriodSeconds);
                    h = Mix(h, pad.ParkEndUT);
                    h = Mix(h, pad.MoonExitUT);
                    h = Mix(h, pad.MaxExitMissSeconds);
                    if (pad.NoParkingReason != null)
                        h = Mix(h, pad.NoParkingReason);
                }
            }
            return h;
        }

        internal static ulong MixSegment(ulong h, OrbitSegment s)
        {
            h = Mix(h, s.startUT);
            h = Mix(h, s.endUT);
            h = Mix(h, s.inclination);
            h = Mix(h, s.eccentricity);
            h = Mix(h, s.semiMajorAxis);
            h = Mix(h, s.longitudeOfAscendingNode);
            h = Mix(h, s.argumentOfPeriapsis);
            h = Mix(h, s.meanAnomalyAtEpoch);
            h = Mix(h, s.epoch);
            h = Mix(h, s.bodyName);
            h = Mix(h, s.isPredicted);
            h = Mix(h, (double)s.orbitalFrameRotation.x);
            h = Mix(h, (double)s.orbitalFrameRotation.y);
            h = Mix(h, (double)s.orbitalFrameRotation.z);
            h = Mix(h, (double)s.orbitalFrameRotation.w);
            h = Mix(h, (double)s.angularVelocity.x);
            h = Mix(h, (double)s.angularVelocity.y);
            h = Mix(h, (double)s.angularVelocity.z);
            return h;
        }

        internal static ulong Mix(ulong h, double value)
        {
            return Mix(h, (ulong)BitConverter.DoubleToInt64Bits(value));
        }

        private static ulong Mix(ulong h, bool value)
        {
            return MixByte(h, value ? (byte)1 : (byte)0);
        }

        internal static ulong Mix(ulong h, int value)
        {
            return Mix(h, (ulong)(uint)value);
        }

        internal static ulong Mix(ulong h, string value)
        {
            if (value == null)
                return Mix(h, -1);
            h = Mix(h, value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                h = MixByte(h, (byte)(c & 0xFF));
                h = MixByte(h, (byte)(c >> 8));
            }
            return h;
        }

        internal static ulong Mix(ulong h, ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                h = MixByte(h, (byte)(value & 0xFF));
                value >>= 8;
            }
            return h;
        }

        private static ulong MixByte(ulong h, byte b)
        {
            h ^= b;
            return h * Prime;
        }
    }
}
