  // Offer a Windows handoff on non-Windows phones/tablets without loading any services.
  (function () {
    var ua = navigator.userAgent, data = navigator.userAgentData;
    var windows = /Windows/i.test(ua) || (data && data.platform === "Windows");
    var mobile = /Android|iPhone|iPad|iPod|Mobile/i.test(ua) ||
      (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1) || (data && data.mobile);
    if (windows || !mobile) return;
    var strings = document.documentElement.lang === "th" ? {{part:handoff-strings.th.js}} : {{part:handoff-strings.en.js}};
    var url = document.querySelector('link[rel="canonical"]').href;
    var cta = document.getElementById("hero-cta");
    var installer = cta.querySelector('a[href$="/YRK.EasyPdf-win-Setup.exe"]');
    if (installer) {
      var notice = document.createElement("p"), direct = document.createElement("a");
      notice.className = "mobile-handoff meta";
      notice.append(document.createTextNode(strings[1]));
      direct.href = installer.href;
      direct.textContent = strings[2];
      notice.append(direct);
      cta.append(notice);
    }
    // Where the page offers the web version, lead with it: the Windows program cannot be installed here.
    var web = cta.querySelector(".web-badge");
    if (web) {
      var label = web.querySelector("strong").textContent;
      web.className = "btn primary big";
      web.textContent = label;
      web.parentNode.prepend(web);
      document.querySelectorAll('.menu > a.btn, .menu-sheet > a.btn').forEach(function (link) {
        link.href = web.href;
        link.textContent = label;
      });
    }
    var status = document.createElement("p");
    status.className = "handoff-status";
    status.setAttribute("role", "status");
    cta.append(status);
    async function copyLink() {
      try {
        await navigator.clipboard.writeText(url);
        status.textContent = strings[3];
      } catch (_) {
        // Fall back when Clipboard API permission or a secure context is unavailable.
        var field = document.createElement("textarea");
        field.value = url;
        field.setAttribute("readonly", "");
        field.setAttribute("aria-label", strings[4]);
        field.className = "handoff-copy";
        document.body.append(field);
        field.select();
        field.setSelectionRange(0, url.length);
        var ok = false;
        try { ok = document.execCommand("copy"); } catch (_) {}
        field.remove();
        if (ok) status.textContent = strings[3];
        else window.prompt(strings[4], url);
      }
    }
    document.querySelectorAll('#hero-cta .store-badge, a.btn[href$="/YRK.EasyPdf-win-Setup.exe"], a.btn[href^="https://apps.microsoft.com/"]').forEach(function (link) {
      var button = document.createElement("button");
      button.type = "button";
      button.className = (link.matches("#hero-cta .store-badge") ? "btn big " + (web ? "outline" : "primary") : link.className) + " handoff-button";
      button.textContent = strings[0];
      if (link.hasAttribute("tabindex")) button.tabIndex = link.tabIndex;
      button.addEventListener("click", async function () {
        if (navigator.share) {
          try { await navigator.share({ title: "YRK PDF", url: url }); return; }
          catch (error) { if (error.name === "AbortError") return; }
        }
        await copyLink();
      });
      link.replaceWith(button);
    });
    document.documentElement.classList.add("mobile-handoff-enabled");
  })();