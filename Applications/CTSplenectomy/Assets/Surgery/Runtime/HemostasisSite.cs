using System;
using System.Collections.Generic;

namespace DCL.Surgery
{
    // Stage 10 escalation at one patient-side hilar stump (surgery lecture v08 00:44-11:43): press rolled gauze without rubbing;
    // if it keeps bleeding, clamp perpendicular to the vessel; then coagulate through the clamp.
    // Teaching scenario, not a bleeding model: a branch injured during dissection or traction keeps bleeding after the press,
    // a stump that only bled before religation stops with the press. No flow, pressure or coagulation time is simulated.
    public enum HemostasisStep { Press, Clamp, Coagulate, Controlled }
    [Serializable] public sealed class SavedHemostasisSite { public int branch, step; public bool persistent, forced; }
    public sealed class HemostasisSite
    {
        public int Branch { get; private set; }
        public bool Persistent { get; private set; }
        public bool Forced { get; private set; }
        public HemostasisStep Step { get; private set; }
        public bool Bleeding => Step != HemostasisStep.Controlled;
        public static int ToolFor(HemostasisStep step) => step == HemostasisStep.Press ? SurgerySession.Gauze : step == HemostasisStep.Clamp ? 5 : step == HemostasisStep.Coagulate ? SurgerySession.Cautery : 0;

        // Sites carried over from stages 8-9: one per branch that was injured or is still open (persistent) or religated after a bleed (ooze).
        // A hemostat left on an open vessel holds it here too.
        public static List<HemostasisSite> CarriedOver(IReadOnlyList<HilarBranch> branches)
        {
            var sites = new List<HemostasisSite>();
            for (int b = 0; b < branches.Count; b++)
                if (branches[b].Damaged || branches[b].Religated || branches[b].Bleeding) sites.Add(new HemostasisSite { Branch = b, Persistent = branches[b].Damaged || branches[b].Bleeding, Step = branches[b].Bleeding && branches[b].ClampedAt >= 0 ? HemostasisStep.Coagulate : HemostasisStep.Press });
            return sites;
        }
        // Practice switch: a clean run still rehearses the full escalation on the first stump without a site.
        public static HemostasisSite Force(List<HemostasisSite> sites, int branchCount)
        {
            for (int b = 0; b < branchCount; b++)
                if (!sites.Exists(s => s.Branch == b)) { var site = new HemostasisSite { Branch = b, Persistent = true, Forced = true }; sites.Add(site); return site; }
            return null;
        }

        // held: seconds the gauze stayed down; travel: how far it slid. Sliding past the limit is rubbing and earns nothing.
        public bool Press(float held, float travel, float holdNeeded, float rubLimit, out string message)
        {
            if (Step != HemostasisStep.Press) { message = Step == HemostasisStep.Clamp ? "압박 후에도 출혈이 계속됩니다. 겸자를 혈관에 수직으로 거세요." : "이 출혈점은 이미 압박했습니다."; return false; }
            if (travel > rubLimit) { message = "거즈로 문지르지 말고 제자리에서 눌러 압박하세요."; return false; }
            if (held < holdNeeded) { message = "거즈를 떼기 전에 더 오래 눌러 압박하세요."; return false; }
            Step = Persistent ? HemostasisStep.Clamp : HemostasisStep.Controlled;
            message = Persistent ? "압박 후에도 출혈이 계속됩니다. 겸자를 혈관에 수직으로 거세요." : "압박으로 출혈이 멈췄습니다.";
            return true;
        }
        public bool Clamp(bool perpendicular, out string message)
        {
            if (Step == HemostasisStep.Press) { message = "먼저 말아 쥔 거즈로 눌러 압박하세요."; return false; }
            if (Step != HemostasisStep.Clamp) { message = "겸자는 이미 걸려 있습니다."; return false; }
            if (!perpendicular) { message = "겸자 턱을 혈관과 수직으로 맞추세요."; return false; }
            Step = HemostasisStep.Coagulate; message = "겸자로 출혈 혈관을 잡았습니다. 전기소작기를 겸자에 대어 소작하세요."; return true;
        }
        // Conductive coagulation: the pencil touches the clamp, not the tissue. Monopolar needs the ground plate confirmed before surgery.
        public bool Coagulate(bool touchesClamp, bool groundPlate, out string message)
        {
            if (Step != HemostasisStep.Coagulate) { message = Step == HemostasisStep.Press ? "먼저 말아 쥔 거즈로 눌러 압박하세요." : "먼저 겸자를 혈관에 수직으로 거세요."; return false; }
            if (!groundPlate) { message = "접지판이 확인되지 않아 단극 소작을 쓸 수 없습니다."; return false; }
            if (!touchesClamp) { message = "조직이 아니라 출혈 혈관을 잡은 겸자에 전기소작기를 대세요."; return false; }
            Step = HemostasisStep.Controlled; message = "겸자를 통해 소작해 출혈이 멈췄습니다."; return true;
        }

        // Assisted completion applies the standard controlled state.
        public void Assist() => Step = HemostasisStep.Controlled;
        public SavedHemostasisSite Save() => new SavedHemostasisSite { branch = Branch, step = (int)Step, persistent = Persistent, forced = Forced };
        public static bool Valid(SavedHemostasisSite s, int branchCount) =>
            s != null && s.branch >= 0 && s.branch < branchCount && s.step >= 0 && s.step <= (int)HemostasisStep.Controlled && (s.persistent || s.step == (int)HemostasisStep.Press || s.step == (int)HemostasisStep.Controlled) && (!s.forced || s.persistent);
        public static HemostasisSite Load(SavedHemostasisSite s, int branchCount)
        {
            if (!Valid(s, branchCount)) throw new ArgumentException("Invalid saved hemostasis site");
            return new HemostasisSite { Branch = s.branch, Step = (HemostasisStep)s.step, Persistent = s.persistent, Forced = s.forced };
        }

        public static string SelfTest()
        {
            void Expect(bool ok, string name) { if (!ok) throw new InvalidOperationException("Hemostasis self-test failed: " + name); }
            const float hold = 3, rub = 10;
            var ooze = new HemostasisSite { Branch = 0 };
            Expect(!ooze.Press(1, 0, hold, rub, out _) && ooze.Step == HemostasisStep.Press, "short press");
            Expect(!ooze.Press(hold, rub + 1, hold, rub, out _) && ooze.Step == HemostasisStep.Press, "rubbing");
            Expect(!ooze.Clamp(true, out _), "clamp before press");
            Expect(ooze.Press(hold, 0, hold, rub, out _) && !ooze.Bleeding, "press stops ooze");
            var injury = new HemostasisSite { Branch = 1, Persistent = true };
            Expect(!injury.Coagulate(true, true, out _), "cautery before clamp");
            Expect(injury.Press(hold, 0, hold, rub, out _) && injury.Step == HemostasisStep.Clamp, "press escalates");
            Expect(!injury.Clamp(false, out _) && injury.Step == HemostasisStep.Clamp, "parallel clamp");
            Expect(injury.Clamp(true, out _) && injury.Step == HemostasisStep.Coagulate, "perpendicular clamp");
            Expect(!injury.Coagulate(false, true, out _) && injury.Bleeding, "cautery on tissue");
            Expect(!injury.Coagulate(true, false, out _) && injury.Bleeding, "no ground plate");
            Expect(injury.Coagulate(true, true, out _) && !injury.Bleeding, "conductive coagulation");
            var clean = new HilarBranch[] { new HilarBranch(), new HilarBranch() };
            var sites = CarriedOver(clean); Expect(sites.Count == 0, "clean run has no site");
            var forced = Force(sites, 2); Expect(forced != null && forced.Persistent && forced.Branch == 0 && Force(sites, 2).Branch == 1 && Force(sites, 2) == null, "forced sites");
            var mid = new HemostasisSite { Branch = 1, Persistent = true }; mid.Press(hold, 0, hold, rub, out _);
            var restored = Load(mid.Save(), 2); Expect(restored.Step == HemostasisStep.Clamp && restored.Persistent, "save round trip");
            Expect(!Valid(new SavedHemostasisSite { branch = 0, step = (int)HemostasisStep.Clamp }, 2) && !Valid(new SavedHemostasisSite { branch = 2 }, 2) && !Valid(new SavedHemostasisSite { forced = true }, 2), "invalid saves rejected");
            return "short-press,rubbing,clamp-before-press,ooze-stops,escalation,parallel-clamp,perpendicular-clamp,cautery-on-tissue,ground-plate,conductive-coagulation,clean-none,forced,save";
        }
    }
}
