(() => {
    "use strict";
    const drawer = document.getElementById("tutor-statistics-drawer");
    const frame = drawer?.querySelector("[data-statistics-drawer-frame]");
    if (!drawer || !frame) return;

    drawer.addEventListener("show.bs.offcanvas", () => {
        if (!frame.getAttribute("src")) frame.src = frame.dataset.src;
    });
    // Keyboard events inside the frame do not bubble to Bootstrap's drawer.
    frame.addEventListener("load", () => {
        const content = frame.contentDocument;
        if (!content) return;
        content.addEventListener("keydown", event => {
            if (event.key !== "Escape" || content.querySelector(".modal.show")) return;
            event.preventDefault();
            bootstrap.Offcanvas.getInstance(drawer)?.hide();
        });
    });
})();
