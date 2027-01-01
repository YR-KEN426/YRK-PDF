  (function () {
    // Every question is in the page. This adds the search box and opens the question a link points to.
    var groups = document.querySelector(".groups"), find = document.getElementById("find"), none = document.getElementById("none");
    var questions = Array.from(groups.querySelectorAll("details")), headings = Array.from(groups.querySelectorAll("h2"));
    var words = questions.map(function (q) { return q.textContent.toLowerCase(); }), topic;
    groups.querySelectorAll("h2, details").forEach(function (item) {
      if (item.tagName === "H2") topic = item; else item.topic = topic;
    });
    function search() {
      var word = find.value.trim().toLowerCase();
      questions.forEach(function (q, i) { q.hidden = words[i].indexOf(word) < 0; });
      headings.forEach(function (h) { h.hidden = !questions.some(function (q) { return q.topic === h && !q.hidden; }); });
      none.hidden = questions.some(function (q) { return !q.hidden; });
    }
    function openTarget() {
      var target = location.hash && document.getElementById(location.hash.slice(1));
      if (!target || !groups.contains(target)) return;
      find.value = "";
      search();
      if (target.tagName === "DETAILS") target.open = true;
      target.scrollIntoView();
    }
    document.getElementById("finder").hidden = false;
    find.addEventListener("input", search);
    window.addEventListener("hashchange", openTarget);
    document.addEventListener("click", function (event) {
      var link = event.target.closest('a[href^="#faq-"]');
      if (link && link.hash === location.hash) openTarget();
    });
    openTarget();
  })();
