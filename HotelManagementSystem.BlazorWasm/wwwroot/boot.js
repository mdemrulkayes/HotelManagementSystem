// The start-up screen only: shows a way out when the application never appears.
(function () {
    "use strict";

    function fail() {
        var boot = document.getElementById("boot");
        if (boot) boot.classList.add("failed");
    }

    document.getElementById("boot-reload").addEventListener("click", function () { location.reload(); });
    window.addEventListener("unhandledrejection", fail);
    window.setTimeout(fail, 30000);
})();
