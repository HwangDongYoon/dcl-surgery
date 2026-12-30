using System;
using System.Collections.Generic;
using System.Linq;

namespace DCL.Surgery
{
    // These are learner confirmations, never observed hand skills or proof of sterility.
    [Serializable]
    public sealed class PreparationReadiness
    {
        public string[] confirmations = Array.Empty<string>();
        public string bladder = "", prepuce = "", scrub = "", gloves = "", performer = "";
        public int fullDrapeDirection;
        public bool legacyFullDrape;
        public static bool AcceptFullDirection(int direction, float x, float z, float firstSide)
        {
            if (float.IsNaN(x)||float.IsNaN(z)||float.IsInfinity(x)||float.IsInfinity(z)) return false;
            switch(direction){
                case 0: return Math.Abs(x)>Math.Abs(z);
                case 1: return Math.Abs(x)>Math.Abs(z)&&Math.Sign(x)!=firstSide;
                case 2: return z>Math.Abs(x);
                case 3: return -z>Math.Abs(x);
                default: return false;
            }
        }
        public static readonly string[] FullDirections = { "양측 첫 번째", "양측 반대편", "머리 쪽", "꼬리 쪽" };
        // One saved amount holds the whole full drape: the sides open one after another, each over an equal share of it.
        // side: place in FullDirections. Returns how far that side is open, 0 to 1.
        public static float FullDrapeSide(float amount,int side)=>Math.Max(0,Math.Min(1,amount*FullDirections.Length-side));
        public static bool ValidSavedFullDrape(PreparationReadiness saved, float amount, bool completed)
        {
            if (saved==null) return true; // Legacy snapshots have no directional evidence; their existing validation remains separate.
            if (!saved.Valid() || float.IsNaN(amount)||float.IsInfinity(amount)||amount<0||amount>1) return false;
            if (saved.legacyFullDrape) return completed && amount==1;
            bool directionsComplete=saved.fullDrapeDirection==FullDirections.Length;
            return directionsComplete==completed && directionsComplete==(amount==1) && amount>=(float)saved.fullDrapeDirection/FullDirections.Length;
        }
        public int ChoiceIndex(string key, string[] choices)
        {
            string value=key=="bladder"?bladder:key=="prepuce"?prepuce:key=="performer"?performer:key=="scrub"?scrub:key=="gloves"?gloves:"";
            return Array.IndexOf(choices,value);
        }
        static readonly string[] Environment = { "zones", "pack-integrity", "pack-dry", "processing", "storage", "case-site", "clipped", "loose-hair", "bladder", "prepuce", "initial-position", "rough-scrub", "transfer", "warmth", "final-position", "ground-plate", "pressure-equipment", "performer" };
        static readonly string[] Team = { "attire", "scrub", "hands", "dry", "gown", "gloves", "gloved" };
        static readonly string[] Final = { "final-application", "contact", "prepuce-boundary", "hand-protection", "field" };
        public bool Has(string key) => Array.IndexOf(confirmations, key) >= 0;
        public bool TeamReady => Team.All(Has);
        public string BeforeScrub => First(Environment) ?? (performer == "same" ? First(Team) : Missing("sterile-performer"));
        public string BeforeDrape => First(Final.Take(2)) ?? First(Team) ?? First(Final.Skip(2));
        string Missing(string key) => Has(key) ? null : key;
        string First(IEnumerable<string> keys) => keys.FirstOrDefault(k => !Has(k));
        public bool CanConfirm(string key, bool afterScrub) => (!afterScrub || BeforeScrub==null) && key!=null && key==(afterScrub?BeforeDrape:BeforeScrub) && ChoiceValid(key);
        public bool Confirm(string key, bool afterScrub)
        {
            if (!CanConfirm(key,afterScrub)) return false;
            confirmations = confirmations.Concat(new[] { key }).ToArray(); return true;
        }
        bool ChoiceValid(string key) => key == "bladder" ? Indication(bladder) : key == "prepuce" ? Indication(prepuce) : key == "performer" ? performer == "same" || performer == "other" : key == "scrub" ? scrub == "brush" || scrub == "rub" : key == "gloves" ? gloves == "closed" || gloves == "open" || gloves == "assisted" : true;
        static bool Indication(string value) => value == "needed" || value == "not-needed";
        public bool Choose(string key, string value)
        {
            if (Has(key)) return false;
            string old;
            switch (key) {
                case "bladder": old=bladder; bladder=value; if (!ChoiceValid(key)) { bladder=old; return false; } break;
                case "prepuce": old=prepuce; prepuce=value; if (!ChoiceValid(key)) { prepuce=old; return false; } break;
                case "performer": old=performer; performer=value; if (!ChoiceValid(key)) { performer=old; return false; } break;
                case "scrub": old=scrub; scrub=value; if (!ChoiceValid(key)) { scrub=old; return false; } break;
                case "gloves": old=gloves; gloves=value; if (!ChoiceValid(key)) { gloves=old; return false; } break;
                default: return false;
            }
            return true;
        }
        public void Contaminate()
        {
            confirmations=confirmations.Where(k => Environment.Contains(k)).ToArray();
            fullDrapeDirection=0;legacyFullDrape=false;
        }
        public bool Valid()
        {
            if (confirmations == null || fullDrapeDirection < 0 || fullDrapeDirection > FullDirections.Length) return false;
            if (legacyFullDrape && fullDrapeDirection!=0) return false;
            if (bladder!=""&&!Indication(bladder) || prepuce!=""&&!Indication(prepuce) || performer!=""&&performer!="same"&&performer!="other" || scrub!=""&&scrub!="brush"&&scrub!="rub" || gloves!=""&&gloves!="closed"&&gloves!="open"&&gloves!="assisted") return false;
            var allowed = Environment.Concat(Team).Concat(Final).Concat(new[] { "sterile-performer" }).ToArray();
            if (confirmations.Distinct().Count()!=confirmations.Length || confirmations.Any(k => !allowed.Contains(k) || !ChoiceValid(k))) return false;
            // Replaying the public sequence rejects fabricated later confirmations in saved data.
            var replay = new PreparationReadiness { bladder=bladder, prepuce=prepuce, scrub=scrub, gloves=gloves, performer=performer };
            foreach (string key in confirmations) {
                bool after=replay.BeforeScrub==null;
                if (!replay.Confirm(key, after)) return false;
            }
            return fullDrapeDirection==0 || BeforeScrub==null && BeforeDrape==null;
        }
        // Saves from before the ground plate item: a confirmed final position implies the standard plate check.
        public PreparationReadiness WithGroundPlate()
        {
            if (Has("ground-plate") || !Has("final-position")) return this;
            var copy = Copy(); var keys = copy.confirmations.ToList(); keys.Insert(keys.IndexOf("final-position") + 1, "ground-plate"); copy.confirmations = keys.ToArray(); return copy;
        }
        public PreparationReadiness Copy() => new PreparationReadiness { confirmations=(string[])confirmations.Clone(), bladder=bladder, prepuce=prepuce, scrub=scrub, gloves=gloves, performer=performer, fullDrapeDirection=fullDrapeDirection, legacyFullDrape=legacyFullDrape };
        public string Label(string key)
        {
            switch (key) {
                case "zones": return "초기 환축 준비 구역·수술실·손 소독 구역과 이동 경로 확인";
                case "pack-integrity": return "기구·가운·수술포 팩의 포장 손상과 개봉 상태 확인";
                case "pack-dry": return "팩이 젖지 않았는지 확인 · 의심되면 교체";
                case "processing": return "멸균 처리·취급 기록 확인 · 테이프 변색만으로 확정하지 않기";
                case "storage": return "팩의 보관·운반 및 청결한 기구대 확인";
                case "case-site": return "환축·수술 부위·보호 상태 확인";
                case "clipped": return "복부 제모가 이미 되어 있는지 확인 · 추가 클리퍼 단계 없음";
                case "loose-hair": return "잔털 제거 상태 확인";
                case "bladder": return bladder=="needed" ? "배뇨·방광 준비 필요: 케이스 지시에 따른 준비 확인" : "방광 준비 필요 여부를 선택 · 비해당 처치를 강제하지 않음";
                case "prepuce": return prepuce=="needed" ? "포피 준비 필요: 케이스 지시에 따른 준비 확인" : "포피 준비 필요 여부를 선택 · 비해당 처치를 강제하지 않음";
                case "initial-position": return "초기 준비 체위와 환축 보호 확인";
                case "rough-scrub": return "초기 비멸균 rough scrub 확인 · 최종 멸균 소독과 구분";
                case "transfer": return "수술실 이동과 준비 구역 분리 확인";
                case "warmth": return "이송·수술 중 보온 준비 확인";
                case "final-position": return "최종 체위·수술 부위·압박 부위 확인";
                case "ground-plate": return "단극 소작용 접지판 위치·접촉 확인";
                case "pressure-equipment": return "모니터링·필요 장비와 환축 보호 확인";
                case "performer": return "최종 소독 수행자 선택 · 같은 수행자는 먼저 멸균 준비";
                case "sterile-performer": return "별도 최종 소독 수행자의 멸균 준비 확인";
                case "attire": return "수술 복장과 장신구 제거 확인";
                case "scrub": return "손 소독 방식 하나 선택 · brush scrub 또는 brushless rub";
                case "hands": return "선택한 방식으로 손·손톱·전완 소독 확인";
                case "dry": return scrub=="rub" ? "선택 제제 지침에 따른 완전 건조 확인" : "선택한 scrub 방식에 맞는 멸균 건조 확인";
                case "gown": return "멸균 가운 착용 확인";
                case "gloves": return "장갑 착용 방식 하나 선택 · closed / open / assisted";
                case "gloved": return "선택 방식의 멸균 장갑 착용과 무균 상태 확인";
                case "final-application": return "세 세트 소독 후 10% 포비돈(또는 4% 클로르헥시딘) 최종 분무 확인";
                case "contact": return "접촉시간 확인 · 포비돈 최소 5분, 클로르헥시딘 0분 · 자동 타이머 판정 아님";
                case "prepuce-boundary": return prepuce=="needed" ? "포피 관리와 수술포 경계 보호 확인" : "포피 처치 비해당 및 수술포 경계 확인";
                case "hand-protection": return "포를 잡는 손과 경계의 오염 방지 확인";
                case "field": return "환축·수술대·기구대 사이 멸균 작업영역과 접촉 확인";
                default: return "준비 확인 완료 · 손동작이나 실제 멸균은 평가하지 않음";
            }
        }
    }
}
