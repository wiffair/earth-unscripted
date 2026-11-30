using System;

namespace Earth33.DriverResponse
{
    /// <summary>Controller tuning, not a validated population model or vehicle actuator model.</summary>
    public sealed class DriverResponseProfile
    {
        public bool IsIdealProfile { get; private set; }
        public double Skill { get; private set; }
        public double NaturalAbility { get; private set; }
        public double PerceptionDelaySeconds { get; private set; }
        public double PreviewSeconds { get; private set; }
        public double FeedbackGain { get; private set; }
        public double ControlTimeConstant { get; private set; }
        public double Precision { get; private set; }
        public double CornerGripUse => .75 * Skill + .25 * NaturalAbility;
        /// <summary>Response frequency bandwidth, not a command sampling/update frequency.</summary>
        public double CommandBandwidthHz { get; private set; }

        private DriverResponseProfile(double skill, double naturalAbility)
        {
            Skill = Unit(skill);
            NaturalAbility = Unit(naturalAbility);
            // Learned judgement dominates; persistent capacity remains independently represented.
            double competence = .75 * Skill + .25 * NaturalAbility;
            IsIdealProfile = Skill == 1 && NaturalAbility == 1;
            // 100% is an explicit ideal benchmark, not a faster human nervous system.
            double humanFraction = IsIdealProfile ? 0 : 1;
            PerceptionDelaySeconds = (.32 - .16 * competence) * humanFraction;
            PreviewSeconds = .75 + .90 * Skill + .25 * NaturalAbility;
            FeedbackGain = .72 + .28 * competence;
            ControlTimeConstant = (.12 - .065 * competence) * humanFraction;
            Precision = IsIdealProfile ? 1 : .72 + .20 * Skill + .08 * NaturalAbility;
            CommandBandwidthHz = 2.0 + 2.5 * competence + 55.5 * (1 - humanFraction);
        }

        public static DriverResponseProfile Create(double skill, double naturalAbility)
        {
            return new DriverResponseProfile(skill, naturalAbility);
        }

        // Fred's human endpoint keeps finite delay even at maximum learned skill.
        // Talent dominates response; acquired judgement dominates anticipation.
        public static DriverResponseProfile CreateExperiential(double skill,double talent,double recoverySkill)
        {
            var profile=new DriverResponseProfile(skill,talent);
            double response=.65*Unit(talent)+.35*Unit(recoverySkill);
            double judgement=.75*Unit(skill)+.25*Unit(talent);
            profile.IsIdealProfile=false;
            profile.PerceptionDelaySeconds=.12+.16*(1-response);
            profile.PreviewSeconds=1+1.2*judgement;
            profile.FeedbackGain=.8+.2*Unit(recoverySkill);
            profile.ControlTimeConstant=.04+.12*(1-response);
            profile.Precision=.85+.15*response;
            profile.CommandBandwidthHz=3+3*response;
            return profile;
        }

        public DriverResponseProfile WithSkill(double skill)
        {
            return Create(skill, NaturalAbility);
        }

        public DriverResponseProfile Learn(double skillIncrement)
        {
            return WithSkill(Skill + FiniteOrZero(skillIncrement));
        }

        public DriverResponseSnapshot Snapshot()
        {
            return new DriverResponseSnapshot {
                IsIdealProfile = IsIdealProfile, Skill = Skill, NaturalAbility = NaturalAbility,
                PerceptionDelaySeconds = PerceptionDelaySeconds, PreviewSeconds = PreviewSeconds,
                FeedbackGain = FeedbackGain, ControlTimeConstant = ControlTimeConstant,
                Precision = Precision, CommandBandwidthHz = CommandBandwidthHz
            };
        }

        private static double Unit(double x) { return Math.Max(0, Math.Min(1, FiniteOrZero(x))); }
        private static double FiniteOrZero(double x) { return double.IsNaN(x) || double.IsInfinity(x) ? 0 : x; }
    }

    /// <summary>Plain serializable DTO; no Unity or JSON package dependency.</summary>
    public sealed class DriverResponseSnapshot
    {
        public bool IsIdealProfile { get; set; }
        public double Skill { get; set; }
        public double NaturalAbility { get; set; }
        public double PerceptionDelaySeconds { get; set; }
        public double PreviewSeconds { get; set; }
        public double FeedbackGain { get; set; }
        public double ControlTimeConstant { get; set; }
        public double Precision { get; set; }
        public double CommandBandwidthHz { get; set; }
    }
}
