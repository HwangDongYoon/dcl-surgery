using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DCL.Surgery
{
    /// <summary>Runtime surgical workspace. All procedural state belongs to SurgerySession.</summary>
    [DisallowMultipleComponent]
    public sealed class SurgeryUI : MonoBehaviour
    {
        private static SurgeryUI active;
        private readonly List<VisualElement> inputSurfaces = new List<VisualElement>();
        private readonly List<Button> toolButtons = new List<Button>();
        private readonly List<VisualElement> stageSegments = new List<VisualElement>();
        private UIDocument document;
        private PanelSettings settings;
        private SurgerySession session;
        private VisualElement root, home, workspace, review, stages, toolRow, progressFill;
        private Label stageName, stageNumber, instruction, status, actionCount, mode, reviewTitle, reviewCount;
        private Button next, skip, back, anatomy, caseReviewButton;
        private Button ctOrganDisplay, finishedOrganDisplay,smoothOrganDisplay;
        private Label organDisplayStatus, organDisplayCoverage;
        private VisualElement organDisplayPanel;
        private bool firstStageReviewShown;
        private int stageSignature = -1;
        private string toolSignature;
        private Font runtimeFont;
        private CTVolumeViewer ctViewer;
        private VisualElement caseModal;
        private VisualElement faultLayer;private Button faultResume;
        private Image ctImage;
        private SliderInt sliceSlider;
        private Label sliceLabel, ctAvailability;
        private Button playback;
        private Button resume;
        private Label gestureHint;
        private VisualElement checklist, instrumentDock;
        private VisualElement bottomArea, navigationRow;private ScrollView toolScroll;private int guideLines=-1;private bool guideRowsCard;
        private ScrollView instructionCard,guideText;
        private ScrollView stageReview;
        private readonly List<Button> checklistButtons = new List<Button>();
        private int checklistStage = -1;
        private Label procedureDetail, interactionProgressLabel;
        private Button guides;
        private VisualElement drapePreparation, drapeCards;
        private readonly List<Button> drapeButtons = new List<Button>();
        private readonly List<Label> drapeStates = new List<Label>();
        private string drapeSignature;
        private VisualElement preparationReadiness;
        private string preparationSignature;
        private Label preparationPrompt;
        private Button preparationConfirm, contamination;
        private VisualElement preparationChoices;
        private DropdownField preparationChoice,skinSutureChoice;
        private Slider examDepth;private Label examResults;private VisualElement examDepthControl;
        private Foldout instructionMenu, toolMenu, viewMenu;
        private int menuStage=-1;private bool borderShown;
        private SurgeryWorld world;
        private VisualElement stepGuide,console;private Button foldButton;private Label consoleBrief;private bool folded;
        private Label guideStart,guideEnd,liveGaugeLabel;private VisualElement liveGauge,liveGaugeBar;
        private Vector2[] guidePath=Array.Empty<Vector2>();

        // Unity shapes the text of a panel on job threads. Twice in about 1,300 starts the app died there (SIGBUS, #323) on the first text of the
        // process, inside contentRect, while the main thread waited for the jobs. Reading it and measuring one label here first runs that code
        // once on the main thread. Call it for whichever panel is built first.
        internal static void CompileTextPath(VisualElement root)
        {
            var label=root.Q<Label>();_=label.contentRect;label.MeasureTextSize("가",100,VisualElement.MeasureMode.AtMost,0,VisualElement.MeasureMode.Undefined);
        }

        private void Awake()
        {
            active = this;
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "DCL surgical workspace";
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("SurgeryTheme");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1600, 1000);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = settings;
            document.sortingOrder = 100;
            root = document.rootVisualElement;
            root.name = "surgery-ui";
            root.pickingMode = PickingMode.Ignore;
            root.AddToClassList("app");
            var stylesheet = Resources.Load<StyleSheet>("SurgeryUI");
            if (stylesheet != null) root.styleSheets.Add(stylesheet);
            runtimeFont = Localization.Watch(root);
            Build();
            CompileTextPath(root);
            root.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Escape || session == null || !session.IsReviewOpen) return;
                CloseCaseReview();
                e.StopPropagation();
            }, TrickleDown.TrickleDown);
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryInputAudit")>=0)root.RegisterCallback<PointerDownEvent>(e=>Debug.Log("DCL_PANEL "+e.position+" target="+e.target),TrickleDown.TrickleDown);
            root.RegisterCallback<GeometryChangedEvent>(_ => FitPanelScale());
            layoutTrace=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryLayoutTrace")>=0;
            // For pictures: the guide starts unfolded on every stage, to see whether a long text fits the card.
            openGuide=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryOpenGuide")>=0;
        }

        // Compact layout and smallest text (#293 PR B, Windows TEXT293-491): the old switch read the root width in panel units, which with
        // ScaleWithScreenSize depends only on the window's aspect (1461 at 1024x768), so a small 4:3 window never went compact while its
        // 10-unit text drew at 7 px. Compact now follows the on-screen scale (the same log-average of width and height ScaleWithScreenSize
        // uses) and, while compact, the panel scale stays at 0.85 or more so the 13-unit compact text floor (SurgeryUI.uss) draws at about
        // 11 px. Display-only engineering choices, no clinical or physical value.
        // Rows-first guide card (Mac decision 2026-12-24): only where the panel is really enlarged, on-screen scale below 0.8 (1024x768 is 0.701,
        // 1280x900 is 0.849 and keeps the 368 guide card). Display-only engineering choice.
        private const float CompactBelowScale=0.9f,CompactScaleFloor=0.85f,RowsFirstBelowScale=0.8f;
        private bool rowsFirst;
        private void FitPanelScale(){
            if(Screen.width<=0||Screen.height<=0)return;
            float auto=Mathf.Pow(2f,Mathf.Lerp(Mathf.Log(Screen.width/(float)settings.referenceResolution.x,2f),Mathf.Log(Screen.height/(float)settings.referenceResolution.y,2f),settings.match));
            bool compact=auto<CompactBelowScale||root.resolvedStyle.width<1100;rowsFirst=auto<RowsFirstBelowScale;
            float extra=compact?Mathf.Max(1f,CompactScaleFloor/auto):1f;
            if(Mathf.Abs(settings.scale-extra)>0.001f||compact!=root.ClassListContains("compact")){settings.scale=extra;Debug.Log("DCL_UI_SCALE screen="+Screen.width+"x"+Screen.height+" auto="+auto.ToString("0.000")+" extra="+extra.ToString("0.000")+" compact="+compact+" rootWidth="+Mathf.RoundToInt(root.resolvedStyle.width));}
            root.EnableInClassList("compact",compact);
        }

        // -surgeryFrameProfile buckets: whole UI update and the step-guide part of it (read and cleared by SurgerySession.LateUpdate).
        public static double UpdateMs,GuideMs,PathMs;
        private void Update(){long start=System.Diagnostics.Stopwatch.GetTimestamp();UpdateBody();UpdateMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
        // -surgeryLayoutTrace (#372 diagnosis): every element of the panel logs its geometry changes, so a layout that does not settle
        // shows which element goes back and forth. Capped at TraceLimit lines; diagnostic only.
        private const int TraceLimit=3000;
        private bool layoutTrace,openGuide;private int traceLines;private readonly HashSet<VisualElement> traced=new HashSet<VisualElement>();
        private static string TraceName(VisualElement e){var s="";for(int i=0;i<3&&e!=null;i++,e=e.parent){string c=null;foreach(var k in e.GetClasses()){c=k;break;}var n=string.IsNullOrEmpty(e.name)?e.GetType().Name+(c!=null?"."+c:""):"#"+e.name;s=s.Length==0?n:n+">"+s;}return s;}
        private void TraceLayout(){
            if(!layoutTrace||traceLines>=TraceLimit)return;
            root.Query<VisualElement>().ForEach(e=>{if(traced.Add(e))e.RegisterCallback<GeometryChangedEvent>(g=>{if(traceLines++<TraceLimit)Debug.Log("DCL_LAYOUT_TRACE f="+Time.frameCount+" "+TraceName(g.target as VisualElement)+" old="+g.oldRect+" new="+g.newRect);});});
        }
        private void UpdateBody()
        {
            TraceLayout();
            if (session == null && SurgerySession.Instance != null)
            {
                session = SurgerySession.Instance;
                world = session.GetComponent<SurgeryWorld>();
                session.Changed += Refresh;
                Refresh();
            }
            if(session!=null&&session.RenderSaveLocked)return;
            if (ctViewer == null && session != null && session.CTViewer != null)
            {
                ctViewer = session.CTViewer;
                ctViewer.Changed += RefreshCT;
                RefreshCT();
            }
            {long guideStart=System.Diagnostics.Stopwatch.GetTimestamp();UpdateStepGuide();double guide=(System.Diagnostics.Stopwatch.GetTimestamp()-guideStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;GuideMs+=guide;SurgeryWorld.UiGuideMs+=guide;}
            var mouse=UnityEngine.InputSystem.Mouse.current;
            bool working=session!=null&&!session.IsHome&&!session.IsComplete&&!session.IsReviewOpen&&mouse!=null&&mouse.leftButton.isPressed&&!PointerOverUI(mouse.position.ReadValue());
            root.EnableInClassList("working",working);
        }

        private void OnDestroy()
        {
            if (session != null) session.Changed -= Refresh;
            if (ctViewer != null) ctViewer.Changed -= RefreshCT;
            if (active == this) active = null;
            if (settings != null) Destroy(settings);
            if (runtimeFont != null) Destroy(runtimeFont);
        }

#if DCL_UI_INPUT_PROBE
        internal static Func<Vector2,bool> PointerOverUIProbe;
#endif
        // Input replay: 2 = the recorded pointer was over the UI, 1 = it was not, 0 = legacy trace (test the live layout).
        internal static int ReplayOverUI;
        internal static void SetHidden(bool hidden){if(active!=null&&active.root!=null)active.root.style.display=hidden?DisplayStyle.None:DisplayStyle.Flex;}
        public static bool PointerOverUI(Vector2 screenPosition)
        {
#if DCL_UI_INPUT_PROBE
            if(PointerOverUIProbe!=null)return PointerOverUIProbe(screenPosition);
#endif
            if(ReplayOverUI!=0)return ReplayOverUI==2;
            if (active == null || active.root == null || active.root.panel == null) return false;
            var panelPoint = RuntimePanelUtils.ScreenToPanel(active.root.panel, new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            foreach (var surface in active.inputSurfaces)
                if (surface.visible && surface.resolvedStyle.display != DisplayStyle.None && IsDisplayed(surface) && surface.worldBound.Contains(panelPoint)) return true;
            return false;
        }
        // PointerOverUI for thousands of points in one frame: which surfaces are shown, and where, is read once.
        internal static Func<Vector2,bool> OverUINow()
        {
#if DCL_UI_INPUT_PROBE
            if(PointerOverUIProbe!=null)return PointerOverUIProbe;
#endif
            if (ReplayOverUI != 0 || active == null || active.root == null || active.root.panel == null) return PointerOverUI;
            var panel = active.root.panel; var shown = new List<Rect>();
            foreach (var surface in active.inputSurfaces) if (surface.visible && IsDisplayed(surface)) shown.Add(surface.worldBound);
            return at =>
            {
                var point = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(at.x, Screen.height - at.y));
                foreach (var area in shown) if (area.Contains(point)) return true;
                return false;
            };
        }

        // Screen x (pixels) of the side console's left edge; Screen.width when no console is laid out (headless runs).
        internal static float? ConsoleScreenLeftForTest;
        public static float ConsoleScreenLeft
        {
            get
            {
                if (ConsoleScreenLeftForTest.HasValue) return ConsoleScreenLeftForTest.Value;
                if (active == null || active.console == null || active.root?.panel == null || !IsDisplayed(active.console)) return Screen.width;
                float panelWidth = active.root.panel.visualTree.layout.width, left = active.console.worldBound.xMin;
                return panelWidth > 0 && float.IsFinite(left) ? left * Screen.width / panelWidth : Screen.width;
            }
        }

        // Screen y (pixels from the top) of the stage bar's bottom edge, below the header; 0 when no stage bar is laid out (headless runs).
        public static float StageBarScreenBottom
        {
            get
            {
                if (active == null || active.stageBar == null || active.root?.panel == null || !IsDisplayed(active.stageBar)) return 0;
                float panelHeight = active.root.panel.visualTree.layout.height, bottom = active.stageBar.worldBound.yMax;
                return panelHeight > 0 && float.IsFinite(bottom) ? bottom * Screen.height / panelHeight : 0;
            }
        }
        private VisualElement stageBar;

        private static bool IsDisplayed(VisualElement element)
        {
            for (var current = element; current != null; current = current.parent)
                if (current.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        private VisualElement Element(string className, VisualElement parent, bool blocks = false)
        {
            var result = new VisualElement { pickingMode = blocks ? PickingMode.Position : PickingMode.Ignore };
            foreach (var token in className.Split(' ')) result.AddToClassList(token);
            parent.Add(result);
            if (blocks) inputSurfaces.Add(result);
            return result;
        }

        private static Label Text(string value, string className, VisualElement parent)
        {
            var result = new Label(value) { pickingMode = PickingMode.Ignore };
            foreach (var token in className.Split(' ')) result.AddToClassList(token);
            parent.Add(result);
            return result;
        }

        private static Button ActionButton(string value, string className, Action callback, VisualElement parent)
        {
            var result = new Button(callback) { text = value };
            foreach (var token in className.Split(' ')) result.AddToClassList(token);
            parent.Add(result);
            return result;
        }

        private void Build()
        {
            stepGuide=Element("app",root);
            stepGuide.generateVisualContent+=DrawStepGuide;
            guideStart=Text("","mode-badge step-guide-label",stepGuide);
            guideEnd=Text("","mode-badge step-guide-label",stepGuide);
            // Live judgement gauge beside the cursor (user 2026-11-28 "D"): the side panel fades while a drag is held.
            liveGauge=Element("live-gauge",stepGuide);liveGaugeLabel=Text("","live-gauge-label",liveGauge);liveGaugeBar=Element("live-gauge-bar",liveGauge);liveGaugeBar.generateVisualContent+=DrawLiveGauge;liveGauge.style.display=DisplayStyle.None;
            var header = Element("header", root);
            var brand = Element("brand", header, true);
            Text("dcl", "brand-mark", brand);
            var brandText = Element("brand-text", brand);
            Text("SURGICAL LAB", "brand-title", brandText);
            Text("CT 기반 수술 시뮬레이션", "brand-subtitle", brandText);
            var meta = Element("header-meta", header, true);
            caseReviewButton = ActionButton("CT · 환축 정보", "text-button", OpenCaseReview, meta);
            caseReviewButton.style.display = DisplayStyle.None;
            ActionButton("참고 자료 ↗", "text-button", () => session?.OpenReferences(), meta);

            home = Element("home", root);
            var homeCard = Element("home-card", home, true);
            var picker = Localization.Picker(); picker.AddToClassList("home-language"); homeCard.Add(picker);
            Text("비장 종양 절제술", "hero-title", homeCard);
            Text("환축·CT 확인부터 피부 봉합까지 13단계", "hero-subtitle", homeCard);
            var caseBlock = Element("case-block", homeCard);
            Text("환축 확인 → 준비 → 절제 → 봉합", "case-title", caseBlock);
            Text("각 단계에서 도구를 골라 환축 위에서 직접 조작합니다.", "body-copy", caseBlock);
            var provenance = Element("provenance", homeCard);
            Text("교육용 수술 시뮬레이션 프로토타입", "muted-small", provenance);
            // Patient choice: golden (default) or Pharaoh (user decision 2026-12-12); choosing reloads the scene with the other exterior.
            var patientChoice = Element("patient-choice", homeCard);
            Text("환축 선택", "eyebrow", patientChoice);
            var patientRow = Element("patient-choice-row", patientChoice);
            foreach (var (id, label) in new[] { (PatientChoice.Golden, "골든 리트리버"), (PatientChoice.Pharaoh, "파라오 하운드") })
                ActionButton(label, "patient-choice-button" + (PatientChoice.Current == id ? " selected" : ""), () => { if (PatientChoice.Current != id) PatientChoice.Request(id); }, patientRow);
            ActionButton("가이드와 함께 시작", "primary-button home-start", () => BeginSession(true), homeCard);
            ActionButton("시험 · 자유 봉합으로 시작", "secondary-button home-independent", () => BeginSession(false), homeCard);
            // Ultrasound guide (user 2026-12-10): a separate mode, not a stage of the surgical protocol.
            ActionButton("초음파 가이드 · 장기 확인", "secondary-button home-ultrasound", () => UltrasoundGuide.Enter(session), homeCard);
            resume = ActionButton("이전 실습 이어하기", "text-button home-resume", () => { firstStageReviewShown = true; session?.Resume(); }, homeCard);
            resume.style.display = DisplayStyle.None;
            Text("첫 단계에서 환축과 CT·병력 정보를 확인합니다.", "home-footnote", homeCard);
            var patientLabel = Element("patient-label", home);
            Text(PatientChoice.IsPharaoh ? "파라오 하운드 · 수술자가 옆에서 본 모습" : "골든 리트리버 · 수술자가 옆에서 본 모습", "patient-caption", patientLabel);
            Text("빈 곳을 드래그하면 이동 · 우클릭 회전 · 휠 확대", "patient-caption", patientLabel);

            workspace = Element("workspace", root);
            stageBar = Element("stage-bar", workspace, true);
            var stageTop = Element("stage-top", stageBar);
            var stageInfo = Element("stage-info", stageTop);
            stageNumber = Text("01 / 01", "stage-number", stageInfo);
            stageName = Text("수술 준비", "stage-name", stageInfo);
            mode = Text("가이드 실습", "mode-badge", stageTop);
            stages = Element("stage-segments", stageBar);

            var monitor = new VitalsMonitor(); workspace.Add(monitor); inputSurfaces.Add(monitor.Sound); // in the free corner beside the stage bar, above the console

            // One translucent console to the side of the operative view holds every panel; it recedes while a gesture is held and folds to a strip on request.
            console=Element("console",workspace);
            var handle=Element("console-handle",console,true);
            foldButton=ActionButton("◧ 메뉴 접기","text-button fold-button",ToggleFold,handle);
            consoleBrief=Text("","console-brief",handle);
            instructionCard = new ScrollView(ScrollViewMode.Vertical) { verticalScrollerVisibility=ScrollerVisibility.Auto, horizontalScrollerVisibility=ScrollerVisibility.Hidden };
            instructionCard.AddToClassList("instruction-card");console.Add(instructionCard);inputSurfaces.Add(instructionCard);
            instructionCard.RegisterCallback<GeometryChangedEvent>(_ => {PositionOrganDisplay();FitConsoleRows();});
            instructionCard.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => FitConsoleRows()); // folded, the card itself keeps its minimum height and reports no change (N188)
            console.RegisterCallback<GeometryChangedEvent>(_ => FitConsoleRows());
            instructionMenu=new Foldout{text="단계 안내",value=false};instructionCard.Add(instructionMenu);
            var instructionBody=instructionMenu.contentContainer;
            // The guide text scrolls in its own box (#293 PR B, Mac 2026-12-24): rows below it that the user has to press (직접 확인,
            // drape cards) get their place first and the text takes the rest of the card (FitConsoleRows).
            guideText=new ScrollView(ScrollViewMode.Vertical){verticalScrollerVisibility=ScrollerVisibility.Auto,horizontalScrollerVisibility=ScrollerVisibility.Hidden};
            guideText.AddToClassList("guide-text");instructionBody.Add(guideText);
            instruction = Text("", "instruction", guideText);
            procedureDetail = Text("", "procedure-detail", instructionBody);
            skinSutureChoice=new DropdownField("피부 봉합",new List<string>{"단순 단속","단순 연속","피내 연속"},0);
            skinSutureChoice.style.flexDirection=FlexDirection.Column;instructionBody.Add(skinSutureChoice);
            skinSutureChoice.RegisterValueChangedCallback(e=>session?.SelectSkinSutureMethod(skinSutureChoice.index));
            examDepthControl=Element("exam-depth-control",instructionBody);Text("바늘 깊이 (mm)","body-copy",examDepthControl);
            examDepth=new Slider(0,1){showInputField=true};examDepthControl.Add(examDepth);
            examDepth.RegisterValueChangedCallback(e=>session?.SetExamDepthMillimetres(e.newValue));
            examResults=Text("","body-copy",instructionBody);
            checklist = Element("semantic-checklist", instructionBody);
            preparationReadiness=Element("semantic-checklist",instructionBody);
            Text("확인 기록용 · 실제 멸균은 평가하지 않음","muted-small",preparationReadiness);
            preparationPrompt=Text("","body-copy",preparationReadiness);
            preparationChoices=Element("checklist-actions",preparationReadiness);
            preparationConfirm=ActionButton("상태 확인 기록", "secondary-button",()=>session?.ConfirmPreparation(session.PreparationConfirmation),preparationReadiness);
            contamination=ActionButton("오염됨 · 소독부터 다시","secondary-button",()=>session?.ReportPreparationContamination(),preparationReadiness);
            drapePreparation = Element("drape-preparation", instructionBody);
            Text("다음 직물을 눌러 환부로 끌어 펼치세요.", "drape-tray-hint", drapePreparation);
            drapeCards = Element("drape-cards", drapePreparation);
            Text("쿼터 드레이프 네 장(절개선 2cm 바깥) → 겹친 모서리에 타월 클램프 네 개 → 창 전체 드레이프(full drape). 전체 드레이프는 양측 먼저, 그다음 머리·꼬리 방향.","drape-tray-hint",drapePreparation);
            var progressTrack = Element("action-progress", instructionBody);
            progressFill = Element("action-progress-fill", progressTrack);
            interactionProgressLabel = Text("", "interaction-progress-label", instructionBody);
            actionCount = Text("", "action-count", instructionBody);
            status = Text("", "status-message", instructionBody);
            gestureHint = Text("도구 선택 → 환축의 해당 부위 조작", "interaction-hint", instructionBody);

            var views = Element("view-controls", console, true);
            viewMenu=new Foldout{text="보기",value=false};views.Add(viewMenu);views=viewMenu.contentContainer;
            ActionButton("측면\n전신", "view-button", () => session?.SetView("overview"), views);
            ActionButton("측면\n수술부", "view-button", () => session?.SetView("operative"), views);
            ActionButton("측면\n확대", "view-button", () => session?.SetView("detail"), views);
            anatomy = ActionButton("해부학", "view-button anatomy-button", () => session?.ToggleAnatomy(), views);
            guides = ActionButton("가이드\nH", "view-button guides-button", () => session?.ToggleGuides(), views);
            Text("수술자가\n옆에서 본 모습", "muted-small", views);
            Text("빈 공간\n드래그 이동\n우클릭 회전\n휠 확대", "muted-small", views);
            organDisplayPanel = Element("anatomy-caption", console, true);
            organDisplayPanel.name = "anatomy-caption";
            Text("장기 표면 표시", "anatomy-label", organDisplayPanel);
            var organDisplayChoices = Element("organ-display-choices", organDisplayPanel);
            ctOrganDisplay = ActionButton("CT 기준", "organ-display-button", () => session?.SetOrganDisplay(false), organDisplayChoices);
            ctOrganDisplay.name = "ct-organ-display";
            finishedOrganDisplay = ActionButton("후처리 표시", "organ-display-button", () => session?.SetOrganDisplay(true), organDisplayChoices);
            finishedOrganDisplay.name = "finished-organ-display";
            smoothOrganDisplay=ActionButton("표면 다듬기", "organ-display-button",()=>session?.SetSurfaceFinishing(true),organDisplayChoices);
            organDisplayStatus = Text("", "anatomy-note", organDisplayPanel);
            organDisplayStatus.name = "organ-display-status";
            organDisplayCoverage = Text("", "anatomy-note", organDisplayPanel);
            organDisplayCoverage.name = "organ-display-coverage";
            Text("비장·종양은 교육용 가상 모형입니다.\nCT 비장 후보는 미확정입니다.", "anatomy-note", organDisplayPanel);

            var bottom = Element("bottom-area", console);
            bottomArea=bottom;
            bottom.RegisterCallback<GeometryChangedEvent>(_ => {PositionOrganDisplay();FitConsoleRows();});
            workspace.RegisterCallback<GeometryChangedEvent>(_ => PositionOrganDisplay());
            var dock = instrumentDock = Element("instrument-dock", bottom, true);
            toolMenu=new Foldout{text="도구 선택",value=false};dock.Add(toolMenu);
            var dockTop = Element("dock-title-row", toolMenu.contentContainer);
            Text("선택한 도구로 환축 위에서 조작", "dock-hint", dockTop);
            // The tool rows scroll (#293 option 가): when the console is short the dock keeps one row and shows its scroller.
            toolScroll=new ScrollView(ScrollViewMode.Vertical){verticalScrollerVisibility=ScrollerVisibility.Auto,horizontalScrollerVisibility=ScrollerVisibility.Hidden};
            toolScroll.AddToClassList("tool-scroll");toolMenu.contentContainer.Add(toolScroll);
            toolRow = Element("tool-row", toolScroll);
            var navigation = navigationRow = Element("navigation", bottom, true);
            back = ActionButton("← 이전", "back-button", () => session?.Back(), navigation);
            next = ActionButton("다음 단계", "primary-button next-button", () => session?.Advance(), navigation);
            Text("미완료 단계는 교육용 표준 완료 상태로 보정되고 보조 기록으로 남습니다.", "navigation-note", navigation);
            // The way out of a stage that is left by taking the next tool (SurgerySession.FlowStage).
            skip = ActionButton("다음 단계", "text-button skip-button", () => session?.Advance(), instructionBody);

            review = Element("review", root);
            var reviewCard = Element("review-card", review, true);
            reviewTitle = Text("", "review-title", reviewCard);
            Text((PatientChoice.IsPharaoh ? "파라오 하운드" : "골든 리트리버") + " · 비장 종양 절제술", "review-subtitle", reviewCard);
            reviewCount = Text("", "review-count", reviewCard);
            Text("확인 버튼으로 답한 단계도 직접 마친 단계에 들어갑니다.\n이 기록은 임상 숙련도나 실제 수술의 안전성을 평가하지 않습니다.", "body-copy", reviewCard);
            stageReview = new ScrollView(ScrollViewMode.Vertical);
            stageReview.AddToClassList("stage-review");
            stageReview.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            reviewCard.Add(stageReview);
            // The last line fades into the card while there is more below, instead of ending in the middle of a letter (N412).
            var fade=new VisualElement{pickingMode=PickingMode.Ignore};fade.AddToClassList("stage-review-fade");fade.generateVisualContent+=DrawFade;stageReview.hierarchy.Add(fade);
            void Fade(){var bar=stageReview.verticalScroller;fade.style.visibility=bar.highValue-bar.value>1?Visibility.Visible:Visibility.Hidden;}
            stageReview.verticalScroller.valueChanged+=_=>Fade();stageReview.contentContainer.RegisterCallback<GeometryChangedEvent>(_=>Fade());stageReview.RegisterCallback<GeometryChangedEvent>(_=>Fade());
            var reviewActions = Element("review-actions", reviewCard);
            ActionButton("처음부터 다시 하기", "primary-button", () => session?.Restart(), reviewActions);
            // The Button never took text colour/size/weight from class rules on this card (SCREEN-CHECK-227); a child Label does.
            var references = ActionButton("", "text-button", () => session?.OpenReferences(), reviewActions);
            Text("참고 자료 보기 ↗", "review-link-text", references).pickingMode = PickingMode.Ignore;
            workspace.style.display = DisplayStyle.None;
            review.style.display = DisplayStyle.None;
            BuildCaseReview();
            BuildFaultRecovery();
        }

        private void ToggleFold()
        {
            folded=!folded;root.EnableInClassList("folded",folded);foldButton.text=folded?"◨ 메뉴 펼치기":"◧ 메뉴 접기";
        }
        private void BuildFaultRecovery()
        {
            faultLayer=Element("fault-recovery",root,true);faultLayer.name="render-fault-recovery";
            faultLayer.style.position=Position.Absolute;faultLayer.style.left=0;faultLayer.style.right=0;faultLayer.style.top=0;faultLayer.style.bottom=0;
            faultLayer.style.backgroundColor=new Color(0.05f,0.07f,0.09f,0.96f);faultLayer.style.justifyContent=Justify.Center;faultLayer.style.alignItems=Align.Center;
            var card=Element("case-modal-card",faultLayer,true);card.style.width=Length.Percent(90);card.style.maxWidth=620;card.style.paddingLeft=24;card.style.paddingRight=24;card.style.paddingTop=24;card.style.paddingBottom=24;
            Text("화면에 문제가 생겼습니다", "case-modal-title",card);
            Text("화면이 맞지 않을 수 있어 방금 한 조작은 저장하지 않았습니다. 마지막으로 저장된 기록은 그대로 있습니다.","body-copy",card).style.whiteSpace=WhiteSpace.Normal;
            Text("저장된 곳부터 이어서 하거나 처음부터 다시 시작하세요. 같은 문제가 또 생기면 프로그램을 껐다가 다시 켜 주세요.","body-copy",card).style.whiteSpace=WhiteSpace.Normal;
            faultResume=ActionButton("저장된 곳부터 이어서", "primary-button", RestoreFromFault,card);faultResume.name="render-fault-resume";
            var reset=ActionButton("처음부터 다시 시작", "secondary-button", ResetFromFault,card);reset.name="render-fault-reset";
            faultLayer.style.display=DisplayStyle.None;
        }
        internal void BindFaultUiForTest(SurgerySession owner){if(session==null){session=owner;world=owner.GetComponent<SurgeryWorld>();session.Changed+=Refresh;}else if(session!=owner)throw new InvalidOperationException("Unexpected UI session");Refresh();}
        internal bool FaultOverlayForTest=>faultLayer.style.display==DisplayStyle.Flex&&home.style.display==DisplayStyle.None&&workspace.style.display==DisplayStyle.None&&review.style.display==DisplayStyle.None&&faultResume.enabledSelf;
        internal bool FaultHiddenForTest=>faultLayer.style.display==DisplayStyle.None;
        internal void RestoreFromFaultForTest()=>RestoreFromFault();
        internal void ResetFromFaultForTest()=>ResetFromFault();
        private void RestoreFromFault(){try{session?.Resume();}catch(Exception error){Debug.LogException(error);}Refresh();}
        private void ResetFromFault(){try{session?.Restart();}catch(Exception error){Debug.LogException(error);}Refresh();}

        private void BuildCaseReview()
        {
            caseModal = Element("case-modal", root, true);
            caseModal.style.display = DisplayStyle.None;
            caseModal.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target == caseModal) CloseCaseReview();
            });
            var card = Element("case-modal-card", caseModal, true);
            var heading = Element("case-modal-heading", card);
            var headingText = Element("case-modal-heading-text", heading);
            Text("CT · 병력 · 병변 정보", "case-modal-title", headingText);
            ActionButton("닫기  ×", "secondary-button modal-close", CloseCaseReview, heading);
            var content = Element("case-modal-content", card);
            var scan = Element("ct-scan", content);
            var imageFrame = Element("ct-image-frame", scan);
            ctImage = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            ctImage.AddToClassList("ct-image");
            imageFrame.Add(ctImage);
            Text("R", "ct-side ct-side-right", imageFrame); Text("L", "ct-side ct-side-left", imageFrame); // sides of the patient, see CTVolumeViewer.Mirrored
            Text("배쪽", "ct-side ct-side-belly", imageFrame); Text("등쪽", "ct-side ct-side-back", imageFrame); // the dog lay on its belly in the scanner and is shown on its back, as in surgery
            ctAvailability = Text("CT 영상을 불러오는 중입니다.", "ct-availability", imageFrame);
            var scanHeader = Element("ct-scan-header", scan);
            Text("CT 단면", "eyebrow", scanHeader);
            sliceLabel = Text("— / —", "ct-slice-label", scanHeader);
            sliceSlider = new SliderInt(0, 1) { showInputField = false };
            sliceSlider.AddToClassList("ct-slice-slider");
            sliceSlider.RegisterValueChangedCallback(e => ctViewer?.SetSlice(e.newValue));
            scan.Add(sliceSlider);
            var scanControls = Element("ct-scan-controls", scan);
            playback = ActionButton("재생  ▷", "primary-button ct-playback", () => ctViewer?.TogglePlayback(), scanControls);
            Text("슬라이더로 촬영 단면을 이동하세요.", "ct-control-note", scanControls);
            var windows = Element("ct-window-controls", scan);
            Text("표시 설정", "ct-window-label", windows);
            ActionButton("연부조직", "ct-window-button", () => ctViewer?.SetWindow(40f, 400f), windows);
            ActionButton("뼈", "ct-window-button", () => ctViewer?.SetWindow(400f, 1800f), windows);
            Text("진단 검증용 설정이 아닙니다.", "ct-window-note", windows);
            var details = new ScrollView(ScrollViewMode.Vertical);
            details.AddToClassList("case-details");
            details.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            content.Add(details);
            Text("가상 병력", "eyebrow accent-text", details.contentContainer);
            Text("보리", "case-detail-title", details.contentContainer);
            Text(PatientChoice.IsPharaoh ? "9세 · 중성화 수컷 · 파라오 하운드 (가상\u00A0설정)" : "9세 · 중성화 수컷 · 골든 리트리버 (가상\u00A0설정)", "case-detail-body", details.contentContainer);
            Text("교육용 가상 병력 · 원본 CT 환축의 실제 병력이 아닙니다.", "case-detail-footnote", details.contentContainer);
            var history = Element("case-detail-section", details.contentContainer);
            Text("내원 경위", "case-detail-label", history);
            Text("최근 2주간 활력과 식욕이 감소하고 산책 중 쉽게 지쳤습니다. 내원 당일 갑자기 주저앉았다가 회복했으며, 보호자가 잇몸이 평소보다 창백한 것을 보고 내원했습니다. 최근 외상이나 출혈성 질환 병력은 없는 것으로 설정했습니다.", "case-detail-body", history);
            var plan = Element("case-detail-section", details.contentContainer);
            Text("검사 소견 · 계획", "case-detail-label", plan);
            Text("가상 진찰에서 창백한 점막과 복부 불편감, 혈액검사에서 빈혈이 확인됩니다. 가상 초음파에서는 비장 종괴와 출혈성 복수가 의심됩니다. 초기 안정화 후 전신 상태를 재평가하고 비장 절제 및 조직검사를 계획합니다. 악성 여부는 수술 전 미확정입니다.", "case-detail-body", plan);
            var lesion = Element("case-detail-section", details.contentContainer);
            Text("이번 실습의 병변", "case-detail-label", lesion);
            Text("교육용으로 추가한 비장 모형 내 가상 병변입니다. 실제 CT에서 확진된 병변이 아닙니다.", "case-detail-body", lesion);
            ActionButton("가상 병변 위치 보기", "case-review-button", () => { CloseCaseReview(); session?.FocusLesion(); }, lesion);
            var provenance = Element("case-detail-provenance", details.contentContainer);
            Text("원본 영상 · 해부학적 확인", "case-detail-label", provenance);
            Text("CT 66053 / 복부 촬영 범위\n원본 CT 환축의 실제 병력·나이·품종은 미제공입니다. " + (PatientChoice.IsPharaoh ? "파라오 하운드는 실제 품종 크기의 합성 전신 외형이며, CT 장기는 그 체격에 맞춰 배율을 조정해 넣었습니다." : "골든 리트리버는 합성 전신 외형이며, CT 장기는 그 체격에 맞춰 배율을 조정해 넣었습니다.") + " 자동 분할 label 50은 비장 후보 미확정 영역이며 판독과 검토가 필요합니다.", "case-detail-body", provenance);
            Text("원본 CT에는 교육용 합성 종양이 포함되어 있지 않습니다. 가상 병변 위치는 3D 모형에서 확인하세요.", "case-detail-footnote", details.contentContainer);
        }

        private void BeginSession(bool practice)
        {
            firstStageReviewShown = false;
            session?.Begin(practice);
        }

        private void OpenCaseReview()
        {
            if (session == null || session.IsHome) return;
            session.IsReviewOpen = true;
            caseModal.style.display = DisplayStyle.Flex;
            RefreshCT();
            playback.Focus();
        }

        internal void CloseCaseReview()
        {
            if (session != null) session.IsReviewOpen = false;
            if (ctViewer != null && ctViewer.IsPlaying) ctViewer.TogglePlayback();
            caseModal.style.display = DisplayStyle.None;
        }

        private void RefreshCT()
        {
            if (ctImage == null) return;
            var count = ctViewer != null ? ctViewer.SliceCount : 0;
            ctImage.image = ctViewer != null ? ctViewer.SliceTexture : null;
            ctAvailability.style.display = ctImage.image == null ? DisplayStyle.Flex : DisplayStyle.None;
            ctAvailability.text = ctViewer == null ? "CT 영상을 불러오는 중입니다." : "표시할 CT 원본 영상이 없습니다.";
            sliceLabel.text = count > 0 ? $"{ctViewer.SliceIndex + 1:000} / {count:000}" : "— / —";
            sliceSlider.highValue = Mathf.Max(0, count - 1);
            sliceSlider.SetValueWithoutNotify(count > 0 ? ctViewer.SliceIndex : 0);
            sliceSlider.SetEnabled(count > 1);
            playback.SetEnabled(count > 1);
            playback.text = ctViewer != null && ctViewer.IsPlaying ? "일시정지  Ⅱ" : "재생  ▷";
        }

        // The two names often begin alike ("지혈·계수", "지혈·계수 확인"): then the longer one says it all.
        string StageAndAction => session.CurrentActionLabel.StartsWith(session.StageTitle, System.StringComparison.Ordinal) ? session.CurrentActionLabel : session.StageTitle + " · " + session.CurrentActionLabel;
        private void Refresh()
        {
            if (session == null) return;
            if(session.RenderSaveLocked){faultLayer.style.display=DisplayStyle.Flex;home.style.display=DisplayStyle.None;workspace.style.display=DisplayStyle.None;review.style.display=DisplayStyle.None;caseModal.style.display=DisplayStyle.None;faultResume.SetEnabled(session.HasSavedSession);return;}
            faultLayer.style.display=DisplayStyle.None;
            if(menuStage!=session.StageIndex){menuStage=session.StageIndex;instructionMenu.value=openGuide||session.IsChecklistStage||session.IsDrapeStage;toolMenu.value=false;}
            // Counts like "1 / 10" stay on one line (no-break spaces, display only; the session strings are unchanged).
            instructionMenu.text=session.AtBorder?"과정 완료 · 다음 도구를 집으세요":System.Text.RegularExpressions.Regex.Replace("단계 안내 · "+(session.ProcedureDetail==session.Instruction?session.CurrentActionLabel:session.ProcedureDetail),@"(\d) / (\d)","$1\u00A0/\u00A0$2");
            toolMenu.text=session.IsChecklistStage&&session.SelectedTool<=0?"도구 선택":"도구 · "+session.ToolNames[session.SelectedTool>=0?session.SelectedTool:session.ExpectedTool]+(session.SelectedTool<0?" 선택":"");
            consoleBrief.text=(session.ProcedureDetail==session.Instruction?StageAndAction:session.StageTitle+" · "+session.ProcedureDetail)+(string.IsNullOrEmpty(session.StatusMessage)?"":"\n"+session.StatusMessage);
            home.style.display = session.IsHome ? DisplayStyle.Flex : DisplayStyle.None;
            workspace.style.display = !session.IsHome && !session.IsComplete ? DisplayStyle.Flex : DisplayStyle.None;
            review.style.display = !session.IsHome && session.IsComplete ? DisplayStyle.Flex : DisplayStyle.None;
            caseReviewButton.style.display = session.IsHome ? DisplayStyle.None : DisplayStyle.Flex;
            // The button is on the start page only, and looking for the file takes 2 ms on Windows.
            if(session.IsHome)resume.style.display = session.HasSavedSession ? DisplayStyle.Flex : DisplayStyle.None;
            if (!session.IsHome && !session.IsComplete && session.StageOrdinal == 0 && !firstStageReviewShown)
            {
                firstStageReviewShown = true;
                OpenCaseReview();
            }
            stageName.text = session.StageTitle;
            stageNumber.text = $"{session.StageOrdinal + 1:00} / {session.StageCount:00}";
            mode.text = session.IsPractice ? "가이드 실습" : "시험 · 자유 봉합";
            examDepthControl.style.display=session.FreeSutureMode?DisplayStyle.Flex:DisplayStyle.None;
            examDepth.highValue=session.ExamDepthMaximumMillimetres;examDepth.SetValueWithoutNotify(session.ExamDepthMillimetres);
            examResults.text=session.ExamSummary;examResults.style.display=!session.IsPractice&&session.StageIndex>=11?DisplayStyle.Flex:DisplayStyle.None;
            instruction.text = session.IsPractice ? session.Instruction : StageAndAction;
            skinSutureChoice.style.display=session.StageIndex==13&&!session.IsHome&&!session.IsComplete?DisplayStyle.Flex:DisplayStyle.None;
            skinSutureChoice.SetEnabled(session.CompletedActions==0&&session.SkinSuture.phase==SuturePhase.Contact);
            skinSutureChoice.SetValueWithoutNotify(skinSutureChoice.choices[(int)session.SkinSuture.method]);
            procedureDetail.text = session.ProcedureDetail;
            procedureDetail.style.display = !session.AtBorder||string.IsNullOrEmpty(session.ProcedureDetail)||session.ProcedureDetail==instruction.text ? DisplayStyle.None : DisplayStyle.Flex; // the card title says it (N179)
            gestureHint.text = session.IsChecklistStage ? (session.StageIndex == 10 ? "살펴본 뒤 항목마다 직접 확인을 누르세요." : "자료와 상태를 살펴본 뒤 직접 확인을 누르세요. 피부의 표시점을 클릭할 필요가 없습니다.") + (session.StageIndex == 10 && session.IsPractice ? " 원하면 도구에서 식염수 그릇과 흡인 팁을 골라, 벌어진 배를 누른 채로 씻고 빨아낼 수 있습니다. 평가하지 않습니다." : "") : session.GestureHint;
            instrumentDock.style.display = session.IsChecklistStage && session.StageIndex != 10 ? DisplayStyle.None : DisplayStyle.Flex;
            RefreshChecklist();
            RefreshPreparation();
            RefreshDrapes();
            status.text = session.StatusMessage;
            status.style.display = string.IsNullOrEmpty(session.StatusMessage)||session.StatusMessage==instruction.text||session.StatusMessage==procedureDetail.text ? DisplayStyle.None : DisplayStyle.Flex;
            actionCount.text = session.RequiredActions > 0 ? $"수행 동작  {session.CompletedActions} / {session.RequiredActions}" : session.StageSubtitle;
            var ratio = Mathf.Clamp01(session.InteractionProgress);
            progressFill.style.width = Length.Percent(ratio * 100f);
            interactionProgressLabel.text = $"현재 동작 진행  {Mathf.RoundToInt(ratio * 100f)}%";
            interactionProgressLabel.style.display = session.IsChecklistStage ? DisplayStyle.None : DisplayStyle.Flex;
            next.SetEnabled(!session.IsHome && !session.IsComplete && (!session.FreeSutureMode||session.CanAdvance));
            var last = session.StageOrdinal == session.StageCount - 1;
            next.text = session.CanAdvance || session.LeavesUnfinished ? last ? "결과 보기" : "다음 단계" : last ? "표준 상태로 완료 후 결과" : "표준 상태로 완료 후 다음";
            next.style.display = session.FlowStage ? DisplayStyle.None : StyleKeyword.Null;
            // Only "이전" is left in these stages: the frame ends behind it instead of running on empty (N136).
            navigationRow.style.alignSelf = session.FlowStage ? Align.FlexStart : StyleKeyword.Null;
            skip.style.display = session.FlowStage ? DisplayStyle.Flex : DisplayStyle.None; skip.SetEnabled(next.enabledSelf); skip.text = next.text;
            // The tool dock opens once when a part is finished: the next tool is taken from it.
            if (session.AtBorder != borderShown) { borderShown = session.AtBorder; if (borderShown) toolMenu.value = true; }
            back.SetEnabled(session.StageOrdinal > 0);
            anatomy.EnableInClassList("selected", session.ShowAnatomy);
            anatomy.text=session.ShowAnatomy?"해부학 끄기":"해부학 켜기";
            guides.EnableInClassList("selected", session.ShowGuides);
            guides.text = session.ShowGuides ? "가이드 켬\nH" : "가이드 끔\nH";
            guides.tooltip = "조작 가이드 표시 전환 · 단축키 H";
            RefreshOrganDisplay();
            reviewTitle.text = session.ExamStopped ? "환자 위험으로\n중단했습니다." : "13단계를\n끝까지 진행했습니다.";
            reviewCount.text = $"직접 마친 단계  {(session.IsPractice ? session.StageCount - session.AssistedStages : session.StagesDoneByHand)}개\n표준 상태로 완료한 단계  {session.AssistedStages}개";
            if (session.IsComplete)
            {
                stageReview.Clear();
                if(session.PatientResult.Length>0)Text(session.PatientResult.Replace(" m","\u00A0m"),"exam-summary",stageReview.contentContainer); // a number keeps its unit (mL, mmHg) on its line; first: below the stitches it was out of view
                if(!session.IsPractice)Text(session.ExamSummary,"exam-summary",stageReview.contentContainer);
                for (var i = 0; i < session.StageCount; i++)
                {
                    // Neighbouring stages passed by the button share one line, so that the stages done by hand are in view (N215).
                    int first = i;
                    if (session.StageReportEmpty(i)) while (i + 1 < session.StageCount && session.StageReportEmpty(i + 1) && session.GetStageSummary(i + 1) == session.GetStageSummary(first)) i++;
                    var row = Element("stage-review-row", stageReview.contentContainer);
                    Text(first == i ? $"{i + 1:00}  {session.StageNames[i]}" : $"{first + 1:00}–{i + 1:00}  {session.StageNames[first]} ~ {session.StageNames[i]}", "stage-review-name", row);
                    Text(session.GetStageSummary(i), "stage-review-result", row);
                    if (!session.StageReportEmpty(i)) Text(session.GetStageReport(i), "stage-review-detail", stageReview.contentContainer);
                }
            }
            if (stageSignature != session.StageCount)
            {
                stageSignature = session.StageCount;
                stages.Clear();
                stageSegments.Clear();
                for (var i = 0; i < session.StageCount; i++)
                {
                    var segment = Element("stage-segment", stages);
                    if (session.StageNames != null && i < session.StageNames.Length) segment.tooltip = session.StageNames[i];
                    stageSegments.Add(segment);
                }
            }
            for (var i = 0; i < stageSegments.Count; i++)
            {
                stageSegments[i].EnableInClassList("done", i < session.StageOrdinal);
                stageSegments[i].EnableInClassList("current", i == session.StageOrdinal);
            }
            var names = session.ToolNames ?? Array.Empty<string>();
            var signature = string.Join("|", names);
            if (toolSignature != signature)
            {
                toolSignature = signature;
                toolRow.Clear();
                toolButtons.Clear();
                for (var i = 0; i < names.Length; i++)
                {
                    var index = i;
                    var button = ActionButton("", "tool-button", () => {session?.SelectTool(index);toolMenu.value=false;}, toolRow);
                    button.tooltip = names[i];
                    var icon = new InstrumentIcon(i) { pickingMode = PickingMode.Ignore };
                    icon.AddToClassList("tool-icon");
                    button.Add(icon);
                    Text(names[i], "tool-label", button);
                    toolButtons.Add(button);
                    if(i>=SurgerySession.SalineBowl)button.PlaceBehind(toolButtons[0]); // first in the dock of stage 10, where the list is longer than its window; the tool numbers stay
                    if(i==1)button.style.display=DisplayStyle.None; // Historical clipper ID retained for asset compatibility.
                    if(i==6)button.style.display=DisplayStyle.None; // Hand-tie ligature is prepared automatically after the forceps pass.
                }
            }
            for (var i = SurgerySession.SalineBowl; i < toolButtons.Count; i++) toolButtons[i].style.display = session.StageIndex == 10 ? DisplayStyle.Flex : DisplayStyle.None;
            for (var i = 0; i < toolButtons.Count; i++) { toolButtons[i].EnableInClassList("selected", i == session.SelectedTool); toolButtons[i].EnableInClassList("next-tool", session.IsPractice && session.AtBorder && i == session.NextStageTool); }
        }

        private void RefreshDrapes()
        {
            drapePreparation.style.display = session.IsDrapeStage ? DisplayStyle.Flex : DisplayStyle.None;
            if (!session.IsDrapeStage) return;
            var names = session.DrapeNames ?? Array.Empty<string>();
            var signature = string.Join("|", names);
            if (drapeSignature != signature)
            {
                drapeSignature = signature;
                drapeCards.Clear();
                drapeButtons.Clear();
                drapeStates.Clear();
                for (var i = 0; i < names.Length; i++)
                {
                    var index = i;
                    var card = new Button { tooltip = names[i] + " · 눌러 환부로 드래그" };
                    card.AddToClassList("drape-card");
                    card.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button == 0 && session != null && session.IsDrapeStage && session.DrapeIndex == index)
                            session.BeginPreparedDrape();
                    }, TrickleDown.TrickleDown);
                    drapeCards.Add(card);
                    var swatch = Element("drape-swatch", card);
                    Element("drape-fold drape-fold-first", swatch);
                    Element("drape-fold drape-fold-second", swatch);
                    Text(names[i], "drape-card-name", card);
                    drapeStates.Add(Text("", "drape-card-state", card));
                    drapeButtons.Add(card);
                }
            }
            for (var i = 0; i < drapeButtons.Count; i++)
            {
                var done = i < session.DrapeIndex;
                var nextDrape = i == session.DrapeIndex;
                drapeButtons[i].SetEnabled(nextDrape);
                drapeButtons[i].EnableInClassList("placed", done);
                drapeButtons[i].EnableInClassList("next-drape", nextDrape);
                drapeStates[i].text = done ? "배치 완료" : nextDrape ? "눌러 끌기" : "대기";
            }
        }

        private void RefreshPreparation()
        {
            bool visible=session.StageIndex>=1&&session.StageIndex<=4;
            preparationReadiness.style.display=visible?DisplayStyle.Flex:DisplayStyle.None;
            if(!visible)return;
            string key=session.PreparationConfirmation;
            preparationPrompt.text=key!=null?session.Preparation.Label(key):session.StageIndex==3?"소독·린스 세 세트를 직접 수행한 뒤 최종 분무·접촉시간을 확인합니다.":session.StageIndex==4?"천이 오염된 것 같으면 아래 단추를 누르세요.":"준비 확인 완료. 아래의 체위·장비·작업영역을 확인하세요.";
            preparationConfirm.style.display=key==null?DisplayStyle.None:DisplayStyle.Flex;
            preparationConfirm.SetEnabled(session.Preparation.CanConfirm(key,session.StageIndex==3));
            string[] values=null,labels=null;
            if(key=="bladder"||key=="prepuce"){values=new[]{"not-needed","needed"};labels=new[]{"비해당","필요 · 케이스 지침 확인"};}
            if(key=="performer"){values=new[]{"same","other"};labels=new[]{"같은 수행자가 최종 소독","별도 멸균 수행자가 최종 소독"};}
            if(key=="scrub"){values=new[]{"brush","rub"};labels=new[]{"Brush scrub","Brushless rub"};}
            if(key=="gloves"){values=new[]{"closed","open","assisted"};labels=new[]{"Closed gloving","Open gloving","Assisted gloving"};}
            if(key!=preparationSignature){
                preparationSignature=key;preparationChoices.Clear();preparationChoice=null;
                if(values!=null){
                    var choice=new DropdownField("한 가지 선택",new List<string>(labels),session.Preparation.ChoiceIndex(key,values));
                    choice.style.flexDirection=FlexDirection.Column;
                    choice.style.flexGrow=1;
                    choice.RegisterValueChangedCallback(e=>{int index=Array.IndexOf(labels,e.newValue);if(index>=0)session.ChoosePreparation(key,values[index]);});
                    preparationChoices.Add(choice);
                    preparationChoice=choice;
                }
            }
            if(preparationChoice!=null){int index=session.Preparation.ChoiceIndex(key,values);preparationChoice.SetValueWithoutNotify(index<0?null:labels[index]);}
            contamination.SetEnabled(!session.IsHome);
            if(session.StageIndex==1)foreach(var button in checklistButtons)button.SetEnabled(session.Preparation.BeforeScrub==null&&!button.ClassListContains("confirmed"));
        }

        private void RefreshOrganDisplay()
        {
            organDisplayPanel.style.display = session.ShowAnatomy ? DisplayStyle.Flex : DisplayStyle.None;
            var finishedSelected = session.FinishedOrgansAvailable && session.UseFinishedOrgans;
            ctOrganDisplay.EnableInClassList("selected", !finishedSelected&&!session.SmoothSurface);
            smoothOrganDisplay.EnableInClassList("selected",!finishedSelected&&session.SmoothSurface);
            finishedOrganDisplay.EnableInClassList("selected", finishedSelected);
            finishedOrganDisplay.SetEnabled(session.FinishedOrgansAvailable);
            organDisplayStatus.text = session.SmoothSurface?"표시용 표면 보정 · CT 원본은 별도 보존":session.OrganDisplayStatus;
            organDisplayStatus.style.display = string.IsNullOrEmpty(organDisplayStatus.text) ? DisplayStyle.None : DisplayStyle.Flex;
            organDisplayCoverage.text = session.OrganDisplayCoverage;
            organDisplayCoverage.style.display = string.IsNullOrEmpty(session.OrganDisplayCoverage) ? DisplayStyle.None : DisplayStyle.Flex;
            PositionOrganDisplay();
        }
        // The console is a flex column, so the panels no longer need absolute-position bookkeeping.
        private void PositionOrganDisplay(){}
        // Console rows (#293 option 가, user 2026-12-23): the open step guide keeps at least 3 text lines, falling back to 2 and then 1
        // when the console is too short (1024x768), and the open tool dock keeps one tool row; the rest of both scrolls. Display counts
        // only (lines, rows), no clinical or physical value.
        private void FitConsoleRows(){
            if(console==null||toolScroll==null||!IsDisplayed(instructionCard)||!IsDisplayed(bottomArea))return;
            float Margins(VisualElement e)=>e.resolvedStyle.marginTop+e.resolvedStyle.marginBottom;
            float Box(VisualElement e)=>e.resolvedStyle.paddingTop+e.resolvedStyle.paddingBottom+e.resolvedStyle.borderTopWidth+e.resolvedStyle.borderBottomWidth;
            bool dockShown=IsDisplayed(instrumentDock),toolsOpen=dockShown&&toolMenu.value,guideOpen=instructionMenu.value;
            float row=toolRow.childCount>0?Mathf.Min(toolRow.layout.height,toolRow[0].layout.height+Margins(toolRow[0])):0;
            // The dock floor is built from its title row (flex-shrink 0), not from the dock's own height: once the dock had been squeezed
            // its height fed back as the floor and the drape stage kept an empty strip with no "도구" title (TEXT293-491 N1).
            // #372 (LOOP372-509): the title row's laid-out height stretched by one pixel each time the bottom-area floor below was written
            // (pixel snapping), so the floor and the title grew together until the layout gave up after 10 passes at 1280x900 p3. The title
            // height now comes from its text, which the floor does not change.
            var toolTitle=toolMenu.Q<Toggle>();var titleLabel=toolTitle.Q<Label>();
            float titleHeight=titleLabel==null?toolTitle.layout.height:Box(toolTitle)+Box(titleLabel.parent)+Margins(titleLabel.parent)+Box(titleLabel)+Margins(titleLabel)
                +titleLabel.MeasureTextSize(titleLabel.text,titleLabel.layout.width,titleLabel.layout.width>0?VisualElement.MeasureMode.Exactly:VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).y;
            float dock=!dockShown?0:Box(instrumentDock)+Margins(toolMenu)+titleHeight+Margins(toolTitle)+(toolsOpen?Box(toolMenu.contentContainer)+row+Margins(toolScroll):0)+Margins(instrumentDock);
            float bottomNeed=Box(bottomArea)+navigationRow.layout.height+Margins(navigationRow)+dock;
            if(!float.IsFinite(bottomNeed))return;
            // #379: heights read back from the layout are snapped to whole screen pixels, so a new minimum height can move a neighbour by one
            // pixel and come back as another minimum. A change of up to one pixel is that rounding and is not written.
            float rounding=Mathf.Max(0.5f,1.01f/console.scaledPixelsPerPoint);
            if(Mathf.Abs(bottomArea.style.minHeight.value.value-bottomNeed)>rounding)bottomArea.style.minHeight=bottomNeed;
            if(!guideOpen){if(instructionCard.style.minHeight.keyword!=StyleKeyword.Null)instructionCard.style.minHeight=StyleKeyword.Null;if(instructionCard.style.maxHeight.keyword!=StyleKeyword.Null)instructionCard.style.maxHeight=StyleKeyword.Null;guideLines=0;return;}
            float others=0;foreach(var child in console.Children())if(child!=instructionCard&&child!=bottomArea&&IsDisplayed(child))others+=child.layout.height+Margins(child);
            float top=guideText.worldBound.yMin-instructionCard.contentContainer.worldBound.yMin,room=console.contentRect.height-others-Margins(instructionCard)-Margins(bottomArea)-bottomNeed-Box(instructionCard)-top;
            float Lines(int n)=>instruction.resolvedStyle.marginTop+instruction.resolvedStyle.marginBottom+instruction.MeasureTextSize("가\n가\n가".Substring(0,2*n-1),0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).y;
            if(!float.IsFinite(room))return;
            // The guide card is the 368 card at every scale: the whole paragraph, then the rows, and only the card scrolls. Where the panel is
            // enlarged (rowsFirst, scale below 0.8) the text had a box of one to three lines with a scroll bar of its own, which could not be read (N188).
            bool rowsCard=rowsFirst;
            if(guideText.verticalScrollerVisibility!=ScrollerVisibility.Hidden)guideText.verticalScrollerVisibility=ScrollerVisibility.Hidden;
            int lines=3;while(lines>1&&Lines(lines)>room)lines--;
            float cardMin=rowsCard?Box(instructionCard)+Mathf.Min(instructionCard.contentContainer.layout.height,top+room):Mathf.Min(Box(instructionCard)+instructionCard.contentContainer.layout.height,Box(instructionCard)+top+Lines(lines));
            if(!float.IsFinite(cardMin))return;
            if(Mathf.Abs(instructionCard.style.minHeight.value.value-cardMin)>rounding||instructionCard.style.minHeight.keyword==StyleKeyword.Null)instructionCard.style.minHeight=cardMin;
            // A row under the lower edge of the card was cut through its strip and read as a broken black bar (N219): the card ends above that row instead.
            float full=top+room,cut=full;var content=instructionCard.contentContainer;
            if(content.layout.height>full)content.Query<VisualElement>().Where(e=>(e is Label||e is Button)&&e!=instruction&&e.worldBound.height>0&&IsDisplayed(e)).ForEach(e=>{float from=e.worldBound.yMin-content.worldBound.yMin,to=e.worldBound.yMax-content.worldBound.yMin;if(from<full&&to>full)cut=Mathf.Min(cut,from);});
            float cardMax=Box(instructionCard)+cut;
            if(cut<full&&cardMax>=cardMin){if(instructionCard.style.maxHeight.keyword!=StyleKeyword.Undefined||Mathf.Abs(instructionCard.style.maxHeight.value.value-cardMax)>rounding)instructionCard.style.maxHeight=cardMax;}
            else if(instructionCard.style.maxHeight.keyword!=StyleKeyword.Null)instructionCard.style.maxHeight=StyleKeyword.Null;
            if(layoutTrace&&traceLines++<TraceLimit)Debug.Log("DCL_FIT_TRACE f="+Time.frameCount+" room="+room+" others="+others+" top="+top+" bottomNeed="+bottomNeed+" lines="+lines+" cardMin="+cardMin+" content="+instructionCard.contentContainer.layout.height+" card="+instructionCard.layout.height+" console="+console.contentRect.height+" titleHeight="+titleHeight+" titleLayout="+toolTitle.layout.height+" rounding="+rounding);
            if(lines!=guideLines||rowsCard!=guideRowsCard){guideLines=lines;guideRowsCard=rowsCard;Debug.Log("DCL_CONSOLE_FIT guideLines="+lines+" card="+(rowsCard?"rowsFirst":"368")+" toolsOpen="+toolsOpen+" room="+Mathf.RoundToInt(room)+" bottomMin="+Mathf.RoundToInt(bottomNeed));}
        }

        private void UpdateStepGuide()
        {
            if(world==null||stepGuide.panel==null)return;
            long pathStart=System.Diagnostics.Stopwatch.GetTimestamp();var screen=world.StepGuidePath(out var start,out var end);PathMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-pathStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            guidePath=new Vector2[screen.Length];
            for(int i=0;i<screen.Length;i++)guidePath[i]=stepGuide.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stepGuide.panel,new Vector2(screen[i].x,Screen.height-screen[i].y)));
            guideStart.style.display=screen.Length>0?DisplayStyle.Flex:DisplayStyle.None;
            guideEnd.style.display=screen.Length>1?DisplayStyle.Flex:DisplayStyle.None;
            // Keep labels outside the path so nearby endpoints cannot exchange or overlap their captions.
            bool reverse=screen.Length>1&&guidePath[0].x>guidePath[guidePath.Length-1].x;
            // While suturing the label stands below its mark: beside it, it covered the seam and the end of the wound (N115).
            float Below(float height)=>session.StageIndex>=10?(float.IsFinite(height)?height:0)/2+world.GuideMarkerRadius+8:0;
            // The scrub path winds round its own start: beside the marks the labels covered the first strokes (N164). Here they stand above every part of the path below them.
            float Top(Vector2 at,float left,float width,float height)
            {
                height=float.IsFinite(height)?height:0;
                // A bleeding end lies in a row with the tied ends: the label stands above all of them that it would cover (N857).
                if(session.HemostasisActive)
                {
                    float over=at.y,wide=float.IsFinite(width)?width:0;for(int b=0;b<SurgerySession.HilarBranchCount;b++){var p=world.StumpScreenPoint(b);if(!float.IsFinite(p.x))continue;var q=stepGuide.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stepGuide.panel,new Vector2(p.x,Screen.height-p.y)));if(q.x>left-16&&q.x<left+wide+16)over=Mathf.Min(over,q.y);}
                    return over-3*world.GuideMarkerRadius-height;
                }
                if(session.StageIndex!=3)return at.y-height/2+Below(height);
                float top=at.y;foreach(var q in guidePath)if(q.x>=left-8&&q.x<=left+(float.IsFinite(width)?width:0)+8)top=Mathf.Min(top,q.y);
                return top-world.GuideMarkerRadius-8-height;
            }
            // The incision ends close to the ends of the drape window: there the labels stand outside the window, not on the skin (N168).
            float Left(Vector2 at,float width,bool onLeft)
            {
                float gap=world.GuideMarkerRadius;if(session.HemostasisActive)return at.x-(float.IsFinite(width)?width:0)/2;if(session.StageIndex==5&&screen.Length>1){var sides=world.WindowScreenSides;float side=stepGuide.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stepGuide.panel,new Vector2(onLeft?sides.x:sides.y,0))).x;if(float.IsFinite(side)){at.x=onLeft?Mathf.Min(at.x,side):Mathf.Max(at.x,side);gap=8;}}
                return onLeft?Mathf.Max(at.x-(float.IsFinite(width)?width:0)-gap,8):at.x+gap;
            }
            if(screen.Length>0){guideStart.text=start;float width=guideStart.resolvedStyle.width,height=guideStart.resolvedStyle.height;guideStart.style.left=Left(guidePath[0],width,!reverse);guideStart.style.top=Top(guidePath[0],guideStart.style.left.value.value,width,height);}
            if(screen.Length>1){guideEnd.text=end;float width=guideEnd.resolvedStyle.width,height=guideEnd.resolvedStyle.height;guideEnd.style.left=Left(guidePath[guidePath.Length-1],width,reverse);guideEnd.style.top=Top(guidePath[guidePath.Length-1],guideEnd.style.left.value.value,width,height);}
            // Guide labels stay left of the side console (#293 PR B, TEXT293-491 N3): a label that would reach the console rows moves left, 8 units clear.
            if(IsDisplayed(console)){float edge=stepGuide.WorldToLocal(new Vector2(console.worldBound.xMin,0)).x-8;foreach(var label in new[]{guideStart,guideEnd}){float w=label.resolvedStyle.width;if(label.style.display==DisplayStyle.Flex&&float.IsFinite(w)&&label.style.left.value.value+w>edge)label.style.left=edge-w;}}
            // The close view of the incision has no room beside the drape window: there the label goes under the end of the window (N167).
            if(session.StageIndex==5&&screen.Length>1)foreach(var label in new[]{guideStart,guideEnd})
            {
                float l=label.style.left.value.value,t=label.style.top.value.value,w=label.resolvedStyle.width,h=label.resolvedStyle.height,over=float.PositiveInfinity,under=float.NegativeInfinity;if(!float.IsFinite(w)||!float.IsFinite(h))continue;
                foreach(var p in world.WindowScreenRim){var q=stepGuide.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stepGuide.panel,new Vector2(p.x,Screen.height-p.y)));if(q.x>l-4&&q.x<l+w+4){over=Mathf.Min(over,q.y);under=Mathf.Max(under,q.y);}}
                if(t+h>over&&t<under)label.style.top=under+8;
            }
            // At the start of the scrub the label lay over the cotton in the hand: once the cotton is there, the label has done its work (N1012).
            var held=session.StageIndex==3?world.HeldToolScreenPoint:null;var tip=held.HasValue?stepGuide.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stepGuide.panel,new Vector2(held.Value.x,Screen.height-held.Value.y))):Vector2.zero;
            foreach(var label in new[]{guideStart,guideEnd}){var s=label.style;bool over=held.HasValue&&tip.x>s.left.value.value-30&&tip.x<s.left.value.value+label.resolvedStyle.width+30&&tip.y>s.top.value.value-30&&tip.y<s.top.value.value+label.resolvedStyle.height+30;s.opacity=over?.15f:1;}
            stepGuide.MarkDirtyRepaint();
            var live=session?.Live;liveGauge.style.display=live.HasValue?DisplayStyle.Flex:DisplayStyle.None;
            if(live.HasValue)
            {
                var gauge=live.Value;var at=stepGuide.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stepGuide.panel,new Vector2(gauge.pointer.x,Screen.height-gauge.pointer.y)));
                float gaugeHeight=liveGauge.resolvedStyle.height;liveGauge.style.left=at.x+world.GuideMarkerRadius;liveGauge.style.top=at.y-(float.IsFinite(gaugeHeight)?gaugeHeight:0)-2*world.GuideMarkerRadius; // above-right: the guide end label sits right of the cursor
                liveGaugeLabel.text=gauge.label+" "+Mathf.RoundToInt(gauge.value*100)+"%";liveGauge.EnableInClassList("out-of-band",!gauge.InBand);liveGaugeBar.MarkDirtyRepaint();
            }
        }
        // Track, accepted band, then the current value: green inside the band, amber outside it.
        private void DrawLiveGauge(MeshGenerationContext context)
        {
            var live=session?.Live;if(!live.HasValue)return;var gauge=live.Value;var rect=liveGaugeBar.contentRect;float w=rect.width,h=rect.height;if(!(w>0&&h>0))return;
            var p=context.painter2D;
            void Box(float from,float to,float top,float bottom,Color colour){p.fillColor=colour;p.BeginPath();p.MoveTo(new Vector2(from*w,top));p.LineTo(new Vector2(to*w,top));p.LineTo(new Vector2(to*w,bottom));p.LineTo(new Vector2(from*w,bottom));p.ClosePath();p.Fill();}
            Box(0,1,0,h,new Color(0.043f,0.165f,0.173f,0.18f));
            Box(gauge.min,Mathf.Max(gauge.max,gauge.min+2/w),0,h,new Color(0.18f,0.62f,0.42f,0.45f));
            Box(0,gauge.value,h*0.25f,h*0.75f,gauge.InBand?new Color(0.18f,0.62f,0.42f,1):new Color(0.76f,0.42f,0,1));
            Box(Mathf.Max(0,gauge.value-1.5f/w),Mathf.Min(1,gauge.value+1.5f/w),0,h,new Color(0.043f,0.165f,0.173f,1));
        }
        private void DrawStepGuide(MeshGenerationContext context)
        {
            if(guidePath.Length==0)return;
            var p=context.painter2D;p.lineCap=LineCap.Round;p.lineJoin=LineJoin.Round;
            // Barely-there guide: a thin white dashed line with a narrow tinted edge.
            var line=new Color(1,1,1,world.GuideAlpha);
            // In the close view of the incision the labels stand outside the drape window, far from their marks: a thin line joins the two (N197).
            if(session.StageIndex==5&&guidePath.Length>1)foreach(var (label,mark) in new[]{(guideStart,guidePath[0]),(guideEnd,guidePath[guidePath.Length-1])})
            {
                float l=label.style.left.value.value,t=label.style.top.value.value,w=label.resolvedStyle.width,h=label.resolvedStyle.height;if(!float.IsFinite(w)||!float.IsFinite(h))continue;
                var at=new Vector2(Mathf.Clamp(mark.x,l+6,l+w-6),Mathf.Clamp(mark.y,t,t+h));var way=at-mark;if(way.magnitude<3*world.GuideMarkerRadius+12)continue;
                p.strokeColor=new Color(1,1,1,.85f);p.lineWidth=1.5f;p.BeginPath();p.MoveTo(mark+way.normalized*world.GuideMarkerRadius);p.LineTo(at);p.Stroke();
            }
            if(guidePath.Length>1)
            {
                // The edge follows the dashes: between them it drew a green stripe of its own over gauze and fat (N205).
                var band=world.GuideColor;band.a=world.GuideEdgeAlpha;p.lineCap=LineCap.Butt;
                Dashes(band,world.GuideHighlightWidth);Dashes(line,world.GuideScreenWidth);
            }
            void Dashes(Color color,float width)
            {
                p.strokeColor=color;p.lineWidth=width;float dash=world.GuideDash,gap=world.GuideGap,phase=0;
                for(int i=1;i<guidePath.Length;i++)
                {
                    var a=guidePath[i-1];var b=guidePath[i];float length=Vector2.Distance(a,b);float at=0;
                    while(at<length)
                    {
                        bool on=phase<dash;float step=Mathf.Min(length-at,on?dash-phase:dash+gap-phase);
                        if(on){p.BeginPath();p.MoveTo(Vector2.Lerp(a,b,at/length));p.LineTo(Vector2.Lerp(a,b,(at+step)/length));p.Stroke();}
                        at+=step;phase=(phase+step)%(dash+gap);
                    }
                }
            }
            foreach(var point in guidePath.Length==1?new[]{guidePath[0]}:new[]{guidePath[0],guidePath[guidePath.Length-1]})
            {p.BeginPath();p.Arc(point,world.GuideMarkerRadius,0,360);p.ClosePath();p.fillColor=line;p.Fill();p.strokeColor=new Color(1,1,1,world.GuideAlpha/2);p.lineWidth=world.GuideOutlineWidth;p.Stroke();}
            // Hilar grabs need the exact point: an opaque crosshair marks the start centre.
            if(world.PreciseGuideStart)
            {
                float arm=world.GuideMarkerRadius*2;p.strokeColor=Color.white;p.lineWidth=world.GuideOutlineWidth;p.lineCap=LineCap.Butt;
                foreach(var axis in new[]{Vector2.right,Vector2.up}){p.BeginPath();p.MoveTo(guidePath[0]-axis*arm);p.LineTo(guidePath[0]+axis*arm);p.Stroke();}
            }
        }

        private Button forceBleedButton;
        private void RefreshChecklist()
        {
            checklist.style.display = session.IsChecklistStage ? DisplayStyle.Flex : DisplayStyle.None;
            if (!session.IsChecklistStage) return;
            var items = session.ChecklistItems ?? Array.Empty<string>();
            if (checklistStage != session.StageOrdinal || checklistButtons.Count != items.Length)
            {
                checklistStage = session.StageOrdinal;
                checklist.Clear();
                checklistButtons.Clear();
                for (var i = 0; i < items.Length; i++)
                {
                    var index = i;
                    var row = Element("checklist-row", checklist);
                    Text(items[i], "checklist-label", row);
                    var actions = Element("checklist-actions", row);
                    row.EnableInClassList("one-line", session.StageOrdinal != 0); // One button fits beside its text; below it, the third button of stage 10 was out of sight (N327).
                    if (session.StageOrdinal == 0)
                    {
                        if (i == 2)
                            ActionButton("위치 보기 ↗", "checklist-inspect", () => session?.FocusLesion(), actions);
                        else
                            ActionButton("자료 보기 ↗", "checklist-inspect", OpenCaseReview, actions);
                    }
                    var confirm = ActionButton("직접 확인", "checklist-confirm", () => session?.ConfirmChecklist(index), actions);
                    checklistButtons.Add(confirm);
                }
                forceBleedButton = null;
                if (session.StageIndex == 10 && session.IsPractice) // an exercise: the exam does not offer it (N978)
                {
                    var row = Element("checklist-row", checklist);
                    Text("출혈 상황 연습 · 깨끗한 혈관 끝에 출혈점을 만들어 압박 → 겸자 → 소작을 연습합니다", "checklist-label", row);
                    forceBleedButton = ActionButton("출혈 만들기", "checklist-inspect", () => session?.ForceBleed(), Element("checklist-actions", row));
                }
            }
            forceBleedButton?.SetEnabled(session.CanForceBleed);
            for (var i = 0; i < checklistButtons.Count; i++)
            {
                var complete = session.IsActionComplete(i);
                checklistButtons[i].text = complete ? "확인 완료 ✓" : "직접 확인";
                checklistButtons[i].SetEnabled(!complete);
                checklistButtons[i].EnableInClassList("confirmed", complete);
                checklistButtons[i].parent.parent.EnableInClassList("confirmed", complete);
            }
        }

        /// <summary>Original symbolic line art. These icons do not represent instrument dimensions.</summary>
        // From clear at the top to the colour of the text (.stage-review-fade: the colour of the card) at the bottom.
        static void DrawFade(MeshGenerationContext context)
        {
            var r=context.visualElement.contentRect;if(r.width<1||r.height<1)return;Color full=context.visualElement.resolvedStyle.color,clear=full;clear.a=0;var mesh=context.Allocate(4,6);
            mesh.SetNextVertex(new Vertex{position=new Vector3(r.xMin,r.yMin,Vertex.nearZ),tint=clear});mesh.SetNextVertex(new Vertex{position=new Vector3(r.xMax,r.yMin,Vertex.nearZ),tint=clear});
            mesh.SetNextVertex(new Vertex{position=new Vector3(r.xMax,r.yMax,Vertex.nearZ),tint=full});mesh.SetNextVertex(new Vertex{position=new Vector3(r.xMin,r.yMax,Vertex.nearZ),tint=full});
            foreach(ushort i in new ushort[]{0,1,2,0,2,3})mesh.SetNextIndex(i);
        }
        private sealed class InstrumentIcon : VisualElement
        {
            private readonly int kind;
            public InstrumentIcon(int index)
            {
                kind = index;
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                var p = context.painter2D;
                p.strokeColor = resolvedStyle.color; // .tool-icon
                p.lineWidth = 1.6f;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                p.fillColor = p.strokeColor;
                switch (kind) // index in SurgerySession.ToolNames; 1 and 6 are hidden
                {
                    case 0: Ring(p, 12, 12, 9); Line(p, 8, 12, 11, 15, 16.5f, 9); break; // check: tick
                    case 2: Line(p, 21, 21, 11, 11); Ring(p, 8, 8, 4.5f, true); break; // iodine swab: soaked ball
                    case 3: Line(p, 3, 4, 21, 4, 21, 20, 3, 20, 3, 4); Line(p, 9, 10, 15, 10, 15, 14, 9, 14, 9, 10); break; // drape with its window
                    case 4: Line(p, 3, 21, 13, 11); Line(p, 11, 9, 20, 3, 15, 13, 11, 9); break; // scalpel: handle and blade
                    case 5: Rings(p); Line(p, 7.5f, 16, 12, 10, 12.7f, 2); Line(p, 16.5f, 16, 12, 10, 11.3f, 2); break; // forceps: closed jaws
                    case 7: Rings(p); Line(p, 7.5f, 16, 17, 2); Line(p, 16.5f, 16, 7, 2); break; // scissors: open blades
                    case 8: Rings(p); Line(p, 7.5f, 16, 12, 10, 12.5f, 6); Line(p, 16.5f, 16, 12, 10, 11.5f, 6); // needle holder: short jaws and a curved needle
                        p.BeginPath(); p.Arc(new Vector2(12, 7), 5.5f, 180, 360); p.Stroke(); break;
                    case 9: Line(p, 21, 21, 11.2f, 11.2f); Ring(p, 8, 8, 4.5f); break; // alcohol swab: clear ball
                    case 10: Line(p, 21, 21, 11, 11); Line(p, 11, 11, 8, 8); Line(p, 3, 8, 5.5f, 6.5f); Line(p, 8, 2.5f, 7, 5); Line(p, 3, 3, 5, 5); break; // cautery: pencil and spark
                    case 11: Line(p, 4, 4, 20, 4, 20, 20, 4, 20, 4, 4); Line(p, 9.3f, 4, 9.3f, 20); Line(p, 14.7f, 4, 14.7f, 20); Line(p, 4, 9.3f, 20, 9.3f); Line(p, 4, 14.7f, 20, 14.7f); break; // gauze: weave
                    case 12: Line(p, 2, 5, 7, 7, 2, 9); Line(p, 7, 7, 16, 7); Line(p, 16, 4, 21, 4, 21, 20, 17, 20, 16, 10, 16, 4); Line(p, 16, 11, 11.5f, 14, 12, 18); break; // vessel sealer: jaws, shaft, grip and lever
                    case 13: Line(p, 2, 9, 22, 9); Line(p, 4, 9, 6, 15, 9, 18, 15, 18, 18, 15, 20, 9); Line(p, 7, 5, 10, 6, 13, 5, 16, 6); break; // saline bowl
                    case 14: Line(p, 3, 21, 15, 9); Line(p, 13, 7, 17, 11); Line(p, 15, 9, 18, 6, 21, 6, 21, 2); Line(p, 5.5f, 16.5f, 6.5f, 17.5f); Line(p, 8, 14, 9, 15); Line(p, 10.5f, 11.5f, 11.5f, 12.5f); break; // suction tip: tube with holes, collar, hose
                }
            }

            private static void Rings(Painter2D p) { Ring(p, 6, 19, 3); Ring(p, 18, 19, 3); }

            private static void Ring(Painter2D p, float x, float y, float r, bool filled = false)
            {
                p.BeginPath(); p.Arc(new Vector2(x, y), r, 0, 360); p.ClosePath(); if (filled) p.Fill(); p.Stroke();
            }

            private static void Line(Painter2D p, params float[] xy)
            {
                p.BeginPath(); p.MoveTo(new Vector2(xy[0], xy[1])); for (var i = 2; i < xy.Length; i += 2) p.LineTo(new Vector2(xy[i], xy[i + 1])); p.Stroke();
            }
        }
    }
}
