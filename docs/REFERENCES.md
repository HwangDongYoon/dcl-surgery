# Reference observations (2026-10-04)

This prototype rehearses a sequence of interactions. It is not a validated surgical protocol or competency assessment. Existing CT label 50 is uncertain; both the separate spleen proxy and its lesion are synthetic. The task counts, target locations, incision window, vessel branches, and stitch spacing are interface fixtures, not operative prescriptions.

## Directly viewed surgery video

VetDojo, **Splenectomy in a dog**, https://www.youtube.com/watch?v=ZCVMcnQxQno (published 2024-08-28; duration 24:25). Browser observations at approximately 04:53, 12:12, and 21:58:

- Early operative view: gloved hands, teal drape and metal retraction define a small working field.
- Open abdomen: reflected tissues show irregular moist surfaces, yellow fat and red/brown viscera. Broad flat solid colours and uniformly shiny organs would be visually misleading.
- Late view: clipped skin has uneven pigmentation and stubble; needle-holder handling and tissue-edge approximation occupy a small field. This was a visual sample, not a review of every operative step.

Video is reference-only. No frames, audio or third-party meshes are redistributed as game assets. 

## Preparation and surgical sequence

University of Minnesota, **Patient prep**: https://open.lib.umn.edu/clinicalskills/chapter/patient-prep/ . Used for the sequence of clipping, aseptic preparation and draping, with attention to contamination direction. The application omits drug dosing and antiseptic concentrations/contact-time prescriptions.

Improve Veterinary Education, Jon Hall, **Clinical skills: emergency splenectomy**: https://improveinternational.com/uk/clinical-library/clinical-skills-emergency-splenectomy . Used for high-level preparation, ventral access, exploration, splenic vascular control, removal, hemostasis/count and closure. Preservation of neighbouring blood supply requires expert anatomical review beyond this prototype.

University of Bristol, **Surgical preparation clinical skills booklets**: https://bristol.ac.uk/vet-school/research/comparative-clinical/veterinary-education/clinical-skills-booklets/surgical-preparation/ . Additional preparation reference for subsequent clinician review.

## Clinical review still required

A veterinarian must approve case-specific positioning, dissection and vascular anatomy, complication paths, layer closure and assessment criteria before clinical training claims are made. Current tests establish software gates and state transitions only.

## Fictional case

Bori: a nine-year-old neutered male Golden Retriever (a synthetic exterior reference breed, not a breed recovered from CT); two weeks of declining activity/appetite and reduced exercise tolerance, then a transient collapse on presentation day. The owner also reports pale gums and no known recent trauma or bleeding disorder; the fictional examination includes pale mucosa and abdominal discomfort, a CBC indicating anemia, and ultrasound concern for a splenic mass with hemorrhagic effusion. These are invented findings, not observations from the loaded CT. The fictional workup raises concern for a splenic mass and intra-abdominal bleeding; after stabilization, the scenario proceeds to splenectomy and histopathology. Malignancy is not presumed confirmed. These signalment/history details are invented for the requested educational case and are not demographics or findings recovered from CT 66053. No drug dose or fabricated lab reference interval is supplied.

Clinical plausibility reference: **Presurgical assessment of splenic tumors in dogs: a retrospective study of 57 cases (2012–2017)**, https://pmc.ncbi.nlm.nih.gov/articles/PMC6265589/ . It describes nonspecific weakness/appetite/activity changes and acute collapse associated with rupture; it does not validate this fictional patient or the simulator.

## Hilar ligation, vascular anatomy and assessment sources (added 2026-11-19)

These are found by web search and read as summaries only. Videos were not watched frame by frame. They are reference-only and nothing is redistributed. Clinical review is still required.

- Clinician's Brief, Fox-Alvarez and Case, **Splenectomy: hilar ligation technique**: https://www.cliniciansbrief.com/article/splenectomy-hilar-ligation-technique . Pedicles are isolated with forceps and double-ligated with 3-0 absorbable suture. A clamp goes on the splenic side before transection. Hilar ligation avoids tying off the pancreatic and left gastroepiploic vessels. Sealing devices are faster than staplers or clips, which are faster than suture. This source supports the hilar judgement model (PR #101).
- Clinician's Brief, **Total splenectomy**: https://www.cliniciansbrief.com/article/total-splenectomy
- Improve International, Jon Hall, **Surgical spontaneous haemoabdomen in dogs and splenectomy**: https://improveinternational.com/uk/clinical-library/surgical-spontaneous-haemoabdomen-in-dogs-and-splenectomy . Do not occlude the pancreatic supply. Double-ligate major vessels. These points are candidates for "wrong ligation" feedback.
- Experimental Animals 2001, stomach arteries of dogs (latex), doi 10.1538/expanim.50.349: https://www.jstage.jst.go.jp/article/expanim/50/4/50_4_349/_article/-char/en . Six or seven short gastric arteries arise from the splenic artery. The left and right gastroepiploic arteries anastomose. This is a population-specific count, not a fixture value.
- University of Minnesota dog/cat anatomy lab guide, nerves and vessels: https://pressbooks.umn.edu/dogcatanatomylabguide/chapter/part-3-nerves-and-vessels . The splenic artery arises from the coeliac artery and gives off short gastric arteries, pancreatic branches and the left gastroepiploic artery.
- Canine splenic ARFI elastography (37 dogs): https://www.ncbi.nlm.nih.gov/pmc/articles/PMC8917151/ . A shear-wave velocity above 2.6 m/s indicated malignancy. This is a stiffness contrast reference for the tumour module, not a tissue modulus.
- Spleen biomechanical model for keyhole surgery simulation (pig capsule work): https://strathprints.strath.ac.uk/id/eprint/2063 . It uses an incompressible, isotropic, exponential nonlinear elastic law.
- Veterinary Surgery 2022, checklist plus modified OSATS validity evidence: https://pmc.ncbi.nlm.nih.gov/articles/PMC9621388 . It has 39 of 40 checklist items and a 1-item global rating, and is a template for the learner report (#9). It is not specific to splenectomy.
- Operative videos for motion reference only (not watched in full):
  - https://www.youtube.com/watch?v=evIxKww_7gw
  - https://www.youtube.com/watch?v=mVnPumUEUd8
  - https://www.youtube.com/watch?v=_qbcqUiLiL0
  - https://www.youtube.com/watch?v=zmPuR9tG34I (SynDaver teaching model)
  - https://vetgirlontherun.com/videos/how-to-perform-a-splenectomy-in-a-dog-with-dr-don-waldron-dacvs-vetgirl-veterinary-continuing-education-videos/
- No public canine abdominal CT with spleen labels was found. TCIA ICDC imaging is canine glioma MR only. The Duke Spleen Data Set (Zenodo 10.5281/zenodo.7636640) is human.
