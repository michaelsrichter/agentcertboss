// Apply a saved choice before styles load, so a returning visitor does not
// see the opposite theme flash. Auto leaves the device's CSS preference alone.
try {
  const choice = localStorage.getItem(`${document.documentElement.dataset.app}-theme`);
  if (choice === 'light' || choice === 'dark') document.documentElement.dataset.theme = choice;
} catch { /* The device theme still works when browser storage is disabled. */ }
