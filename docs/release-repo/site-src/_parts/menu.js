  (function () {
    var header = document.querySelector(".top");
    var help = header.querySelector(".help");
    var helpToggle = help.querySelector(".help-toggle");
    var panel = document.getElementById("help-panel");
    var menuToggle = header.querySelector(".menu-toggle");
    var sheet = document.getElementById("menu-sheet");
    var firstLink = sheet.querySelector("a");
    var desktop = window.matchMedia("(min-width: 901px)");

    var currentPage = document.body.dataset.page;
    document.querySelectorAll("[data-nav-page]").forEach(function (link) {
      if (link.dataset.navPage === currentPage) link.setAttribute("aria-current", "page");
    });

    function positionPanel() {
      panel.style.removeProperty("--help-shift");
      var bounds = panel.getBoundingClientRect();
      var rightLimit = document.documentElement.clientWidth - 16;
      var shift = Math.max(16 - bounds.left, Math.min(0, rightLimit - bounds.right));
      panel.style.setProperty("--help-shift", shift + "px");
    }

    function setHelp(open) {
      panel.hidden = !open;
      helpToggle.setAttribute("aria-expanded", String(open));
      if (open) positionPanel();
    }

    function setSheet(open) {
      sheet.hidden = !open;
      menuToggle.setAttribute("aria-expanded", String(open));
      document.body.classList.toggle("menu-sheet-open", open);
      if (open) firstLink.focus();
      else (desktop.matches ? helpToggle : menuToggle).focus();
    }

    helpToggle.addEventListener("click", function () { setHelp(panel.hidden); });
    help.addEventListener("focusout", function (event) {
      if (!help.contains(event.relatedTarget)) setHelp(false);
    });
    document.addEventListener("click", function (event) {
      if (!help.contains(event.target)) setHelp(false);
    });

    menuToggle.addEventListener("click", function () { setSheet(true); });
    sheet.addEventListener("click", function (event) {
      if (event.target.closest("a[href], .menu-close, .handoff-button")) setSheet(false);
    });
    document.addEventListener("focusin", function (event) {
      if (!sheet.hidden && !sheet.contains(event.target)) firstLink.focus();
    });
    document.addEventListener("keydown", function (event) {
      if (event.key === "Escape") {
        if (!sheet.hidden) {
          event.preventDefault();
          setSheet(false);
        } else if (!panel.hidden) {
          event.preventDefault();
          setHelp(false);
          helpToggle.focus();
        }
      }
      if (event.key === "Tab" && !sheet.hidden) {
        // The phone handoff replaces the last download link with a button.
        var controls = sheet.querySelectorAll("a[href], button");
        var last = controls[controls.length - 1];
        if (event.shiftKey && document.activeElement === firstLink) {
          event.preventDefault();
          last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
          event.preventDefault();
          firstLink.focus();
        }
      }
    });
    desktop.addEventListener("change", function () {
      if (desktop.matches && !sheet.hidden) setSheet(false);
      if (!desktop.matches) setHelp(false);
    });
    window.addEventListener("resize", function () {
      if (!panel.hidden) positionPanel();
    });
  })();
