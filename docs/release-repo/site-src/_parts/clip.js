  (function () {
    // The video file is requested only after a click: preload is "none" and nothing plays by itself.
    var clip = document.getElementById("clip"), play = document.getElementById("play");
    var marks = Array.from(document.querySelectorAll(".marks button"));
    clip.controls = false;
    play.hidden = false;
    play.addEventListener("click", function () { clip.play().catch(function () {}); clip.focus(); });
    clip.addEventListener("play", function () { clip.controls = true; play.hidden = true; }, { once: true });
    marks.forEach(function (mark) {
      mark.disabled = false;
      mark.addEventListener("click", function () {
        var time = Number(mark.dataset.t);
        if (clip.readyState) clip.currentTime = time;
        else clip.addEventListener("loadedmetadata", function () { clip.currentTime = time; }, { once: true });
        clip.play().catch(function () {});
      });
    });
    clip.addEventListener("timeupdate", function () {
      var now = marks.filter(function (mark) { return clip.currentTime >= Number(mark.dataset.t) - 0.05; }).pop();
      marks.forEach(function (mark) {
        if (mark === now) mark.setAttribute("aria-current", "true"); else mark.removeAttribute("aria-current");
      });
    });
  })();
