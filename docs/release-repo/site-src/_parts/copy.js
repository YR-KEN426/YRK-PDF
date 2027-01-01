  // Copy buttons appear only where the browser can copy; the command can always be selected by hand.
  document.querySelectorAll(".copy").forEach(function (button) {
    if (!navigator.clipboard) return;
    var label = button.textContent;
    button.hidden = false;
    button.setAttribute("aria-live", "polite");
    button.addEventListener("click", function () {
      navigator.clipboard.writeText(button.dataset.copy).then(function () {
        button.textContent = button.dataset.done;
        setTimeout(function () { button.textContent = label; }, 2500);
      }).catch(function () {});
    });
  });
