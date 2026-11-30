using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Local practice feedback in virtual seconds, not a race-time penalty or a
    /// physical force. Brief, shallow four-wheel excursions cost little; time
    /// gained while outside cannot become a rewarded shortcut. Rates are explicit
    /// game-policy assumptions to be evaluated in native practice, not measurements.
    /// </summary>
    internal static class FredCornerReward
    {
        public const string Recipe = "fred-local-corner-reward-v2-approach-provenance";
        const double OutsideSecondCost = .5;
        const double OutsideMetreSecondCost = .25;
        internal const float CorrectionCellMetres = 16;
        internal const float CorrectionRadiusMetres = 45;
        internal const float MaximumMarginMetres = 1.5f;
        internal const int MaximumCorrections = 32;

        public static double Penalty(double secondsOutside, double metreSecondsOutside)
        {
            if (double.IsNaN(secondsOutside) || double.IsInfinity(secondsOutside) || secondsOutside < 0 ||
                double.IsNaN(metreSecondsOutside) || double.IsInfinity(metreSecondsOutside) || metreSecondsOutside < 0)
                throw new ArgumentException("Finite nonnegative track-limit exposure required");
            return OutsideSecondCost * secondsOutside + OutsideMetreSecondCost * metreSecondsOutside;
        }

        public static JObject Evaluate(JObject passage, JObject baseline)
        {
            bool eligible=(bool?)passage["windowComplete"]==true&&(bool?)passage["trackLimitsKnown"]==true&&(bool?)passage["collisionOrDamage"]!=true;
            double penalty = eligible?Penalty((double?)passage["outsideSeconds"] ?? 0, (double?)passage["outsideMetreSeconds"] ?? 0):0;
            double gain = !eligible||baseline == null ? 0 : (double)baseline["seconds"] - (double)passage["seconds"];
            // A cut may still teach control/geometry, but cannot bank faster time.
            double creditedGain = (double?)passage["outsideSeconds"] > 0 ? Math.Min(0, gain) : gain;
            return new JObject { ["recipe"] = Recipe, ["penaltySeconds"] = penalty,
                ["rawTimeGainSeconds"] = gain, ["creditedTimeGainSeconds"] = creditedGain,
                ["rewardSeconds"] = creditedGain - penalty,["eligible"]=eligible,
                ["legal"] = (bool?)passage["trackLimitsKnown"] == true && (double?)passage["outsideSeconds"] == 0,
                ["units"] = "virtual comparison seconds; elapsed lap time and physical grip unchanged" };
        }

        // Comparable arrival means position, speed and rotation have settled,
        // not just that a fixed amount of time has elapsed after a shortcut.
        public static bool FairApproach(float legalMetres,float speed,float expectedSpeed,float lineError,
            float headingErrorRadians,float yawErrorRadiansPerSecond,float bodySlipRadians,bool returnedBrakingEnergy=false)
        {
            return legalMetres>=120&&!float.IsNaN(expectedSpeed)&&(Math.Abs(speed-expectedSpeed)<=1.5f||returnedBrakingEnergy&&speed<=expectedSpeed+1.5f)&&Math.Abs(lineError)<=.4f&&
                Math.Abs(headingErrorRadians)<=.025f&&Math.Abs(yawErrorRadiansPerSecond)<=.1f&&Math.Abs(bodySlipRadians)<=.025f;
        }

        public static void ValidateCorrections(JArray corrections)
        {
            if (corrections == null || corrections.Count > MaximumCorrections) throw new ArgumentException("Local margin capacity");
            foreach (JObject item in corrections)
            {
                float station = (float?)item["sourceMetres"] ?? float.NaN, margin = (float?)item["marginMetres"] ?? float.NaN;
                if (float.IsNaN(station) || float.IsInfinity(station) || station < 0 ||
                    float.IsNaN(margin) || float.IsInfinity(margin) || margin < 0 || margin > MaximumMarginMetres ||
                    (int?)item["legalRepeats"] < 0) throw new ArgumentException("Invalid local track margin");
            }
        }

        // Only the offending part of the corner gains clearance. Legal kerb use
        // changes nothing. These smooth geometric corrections never reduce grip.
        public static bool UpdateCorrections(JObject record, JObject passage)
        {
            if ((bool?)passage["windowComplete"] != true || (bool?)passage["trackLimitsKnown"] != true ||
                (bool?)passage["collisionOrDamage"] == true || (bool?)passage["streaming"] == true) return false;
            var corrections = record["trackLimitCorrections"] as JArray;
            if (corrections == null) record["trackLimitCorrections"] = corrections = new JArray();
            ValidateCorrections(corrections);
            bool changed = false;
            foreach (JObject exposure in (JArray)passage["outsideCells"])
            {
                float source = (float)exposure["sourceMetres"];
                JObject correction = null;
                foreach (JObject existing in corrections)
                    if (Math.Abs((float)existing["sourceMetres"] - source) < .01f) { correction = existing; break; }
                if (correction == null)
                {
                    if (corrections.Count >= MaximumCorrections) continue;
                    correction = new JObject { ["sourceMetres"] = source, ["marginMetres"] = 0, ["legalRepeats"] = 0 };
                    corrections.Add(correction);
                }
                float increment = Mathf.Min(.3f, .025f + .2f * (float)exposure["peakDepthMetres"] + .12f * (float)exposure["seconds"]);
                float old = (float)correction["marginMetres"];
                correction["marginMetres"] = Mathf.Min(MaximumMarginMetres, old + increment);
                correction["legalRepeats"] = 0;
                changed |= (float)correction["marginMetres"] > old;
            }
            // Explore a little closer only after repeated locally legal successes.
            if ((bool?)passage["clean"] == true)
                foreach (JObject correction in corrections)
                {
                    int repeats = (int)correction["legalRepeats"] + 1;
                    correction["legalRepeats"] = repeats;
                    if (repeats < 8) continue;
                    correction["legalRepeats"] = 0;
                    float old = (float)correction["marginMetres"];
                    correction["marginMetres"] = Mathf.Max(0, old - .02f);
                    changed |= (float)correction["marginMetres"] != old;
                }
            return changed;
        }

        public static float MarginAt(JArray corrections, float station)
        {
            float reserve = 0;
            if (corrections == null) return reserve;
            foreach (JObject correction in corrections)
            {
                float distance = Math.Abs(station - (float)correction["sourceMetres"]);
                if (distance >= CorrectionRadiusMetres) continue;
                float weight = .5f + .5f * Mathf.Cos(Mathf.PI * distance / CorrectionRadiusMetres);
                reserve = Mathf.Max(reserve, (float)correction["marginMetres"] * weight);
            }
            return reserve;
        }
    }
}
