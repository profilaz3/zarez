// Frozen dictation checks. See verification/prompts/results.json for every case.
const writerTests={
  boltq3:{"date":"Dec 4, 2026","released":"2026-12-04","org":"NVIDIA","quant":"Q3_K_M","scores":[4,7,8,3],"kept":22,"clean":15,"speed":[360,874]},
  boltq2:{"date":"Dec 4, 2026","released":"2026-12-04","org":"NVIDIA","quant":"Q2_K","scores":[4,6,7,3],"kept":20,"clean":14,"speed":[366,755]},
  boltq40:{"date":"Dec 4, 2026","released":"2026-12-04","org":"NVIDIA","quant":"Q4_0","scores":[3,7,6,2],"kept":18,"clean":11,"speed":[360,780]},
  bolt2:{"date":"Dec 4, 2026","released":"2026-12-04","org":"NVIDIA","quant":"Q4_K_M","scores":[3,7,8,2],"kept":20,"clean":13,"speed":[379,889]},
  bonsai4:{"date":"Oct 15, 2026","released":"2026-10-15","org":"PrismML","quant":"Q2_0","scores":[4,3,7,3],"kept":17,"clean":11,"speed":[498,1190]},
  qwen4:{"date":"Mar 2, 2026","released":"2026-03-02","org":"Qwen","quant":"Q4_K_M","scores":[6,6,7,3],"kept":22,"clean":19,"speed":[737,1501]},
  gemma2:{"date":"Apr 2, 2026","released":"2026-04-02","org":"Google","quant":"Q4_K_M","scores":[2,6,8,3],"kept":19,"clean":13,"speed":[369,892]},
  nanbeige:{"date":"Dec 8, 2026","released":"2026-12-08","org":"Nanbeige","quant":"Q4_K_M","scores":[6,6,4,3],"kept":19,"clean":8,"speed":[1091,3517]},
  pocket:{"date":"Nov 23, 2026","released":"2026-11-23","org":"Tencent","quant":"Q4_K_M","scores":[2,6,7,2],"kept":17,"clean":8,"speed":[215,1051]},
  aion:{"date":"Nov 18, 2026","released":"2026-11-18","org":"Microsoft","quant":"Q4_K_M","scores":[1,2,2,2],"kept":7,"clean":4,"speed":[383,1149]},
  liquid:{"date":"Oct 27, 2026","released":"2026-10-27","org":"Liquid AI","quant":"Q4_K_M","scores":[0,4,5,0],"kept":9,"clean":3,"speed":[298,1087]},
  bonsai2:{"date":"Oct 15, 2026","released":"2026-10-15","org":"PrismML","quant":"Q2_0","scores":[1,2,5,2],"kept":10,"clean":4,"speed":[251,459]},
  mini2:{"date":"Sep 7, 2026","released":"2026-09-07","org":"OpenBMB","quant":"Q4_K_M","scores":[5,3,7,3],"kept":18,"clean":4,"speed":[368,1041]},
  granite3:{"date":"Aug 25, 2026","released":"2026-08-25","org":"IBM","quant":"Q4_K_M","scores":[3,2,5,2],"kept":12,"clean":9,"speed":[575,1514]},
  qwen2:{"date":"Mar 2, 2026","released":"2026-03-02","org":"Qwen","quant":"Q4_K_M","scores":[3,2,7,2],"kept":14,"clean":9,"speed":[335,752]},
  qwen08:{"date":"Mar 2, 2026","released":"2026-03-02","org":"Qwen","quant":"Q4_K_M","scores":[2,0,4,0],"kept":6,"clean":2,"speed":[406,601]},
  ministral3:{"date":"Dec 2, 2025","released":"2025-12-02","org":"Mistral AI","quant":"Q4_K_M","scores":[3,0,3,2],"kept":8,"clean":5,"speed":[487,1339]},
  bolt:{"date":"Oct 23, 2026","released":"2026-10-23","org":"NVIDIA","quant":"Q4_K_M","scores":[7,7,9,3],"kept":26,"clean":21,"speed":[]},
  gemma4:{"date":"Apr 2, 2026","released":"2026-04-02","org":"Google","quant":"Q4_K_M","scores":[6,6,8,4],"kept":24,"clean":20,"speed":[]},
  gemma12:{"date":"Jun 3, 2026","released":"2026-06-03","org":"Google","quant":"Q4_K_M","scores":[9,7,8,4],"kept":28,"clean":23,"speed":[]},
  qwen9:{"date":"Mar 2, 2026","released":"2026-03-02","org":"Qwen","quant":"Q4_K_M","scores":[7,9,9,4],"kept":29,"clean":21,"speed":[]},
}

// Windows writing worker under Wine 10. See verification/prompts/bolt-windows-comparison.json.
const boltTests={
  "boltq3": {
    "ms": [
      504,
      1384,
      401,
      958
    ],
    "answer": "I reviewed the onboarding recordings yesterday. Some users did not see the skip button. Rebuilding the whole thing will take too long, so we won't do that.\n\nLet's first try making the skip button easier to see for new accounts for two weeks. Then, we will check if more people finish setup. If it doesn't help, we should go back to the current setup.\n\nPlease let Nadia know before the test starts."
  },
  "bolt": {
    "ms": [
      987,
      1611,
      688,
      1757
    ],
    "answer": "Let's first try making the skip button easier to see for new accounts for two weeks and check if more people finish setup. If it doesn't help, we should go back to what we have now.\n\nCould you let Nadia know before the test starts?"
  },
  "sample": "So I thought quite a lot about this, I mean, the whole onboarding thing, and I watched a few recordings yesterday and it looked like some folks just didn't see the skip button. We could rebuild the whole thing but that's going to take forever, so no, let's not do that. Can we first try making the skip button easier to see, just for new accounts, for two weeks? Then check whether more people finish setup. I don't know if it'll help. And if it doesn't, we should go back to what we have now. Also, could you let Nadia know before the test starts?"
}
