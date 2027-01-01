  (function () {
    // Mark the page being read, and close the phone menu after a choice, a click elsewhere or Escape.
    var menu = document.querySelector(".menu");
    document.querySelectorAll('[data-nav-page="' + document.body.dataset.page + '"]').forEach(function (link) {
      link.setAttribute("aria-current", "page");
    });
    document.addEventListener("click", function (event) {
      if (menu.open && (!menu.contains(event.target) || event.target.closest("a"))) menu.open = false;
    });
    document.addEventListener("keydown", function (event) {
      if (event.key === "Escape" && menu.open) { menu.open = false; menu.querySelector("summary").focus(); }
    });
  })();
