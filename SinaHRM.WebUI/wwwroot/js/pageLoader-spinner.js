(function (window, document, $) {
    'use strict';

    if (!$) throw new Error('PageLoader: jQuery must load first.');
    if (window.PageLoader) return;

    const config = { text: 'لطفاً صبر کنید...', ajax: false, delay: 150 };
    let loader = null, message = null, manualVisible = false;
    let pendingRequests = 0, showTimer = null;

    function injectStyles() {
        if (document.getElementById('app-page-loader-styles')) return;

        const style = document.createElement('style');
        style.id = 'app-page-loader-styles';
        style.textContent = `
            #kt_post { position: relative; min-height: 320px; }
            #app-page-content { display: block; width: 100%; }
            #app-page-loader {
                position: absolute !important; inset: 0 !important; z-index: 20 !important;
                display: none !important; align-items: center !important;
                justify-content: center !important; flex-direction: column !important;
                gap: 1rem !important; min-height: 320px; width: 100%;
                opacity: 1 !important; visibility: visible !important;
                pointer-events: all !important; backdrop-filter: blur(3px);
                border-radius: .475rem;
            }
            #app-page-loader.is-visible { display: flex !important; }
            #kt_post.page-loader-active #app-page-content { display: none !important; }
            html[data-sina-theme="light"] #app-page-loader,
            body:not(.dark-mode) #app-page-loader {
                background: rgba(255,255,255,.96) !important; color: #181c32 !important;
            }
            html[data-sina-theme="dark"] #app-page-loader,
            body.dark-mode #app-page-loader {
                background: rgba(16,18,24,.96) !important; color: #f5f8fa !important;
            }
            #app-page-loader .spinner-border {
                display: inline-block !important; width: 3rem !important; height: 3rem !important;
                border: .25em solid #009ef7 !important; border-left-color: transparent !important;
                border-radius: 50% !important;
                animation: app-page-loader-spin .75s linear infinite !important;
            }
            #app-page-loader > span:last-child {
                display: block !important; font-size: 1rem !important; font-weight: 600 !important;
                margin-top: .5rem !important; opacity: 1 !important;
            }
            html[data-sina-theme="light"] #app-page-loader > span:last-child,
            body:not(.dark-mode) #app-page-loader > span:last-child { color: #181c32 !important; }
            html[data-sina-theme="dark"] #app-page-loader > span:last-child,
            body.dark-mode #app-page-loader > span:last-child { color: #f5f8fa !important; }
            @keyframes app-page-loader-spin { to { transform: rotate(360deg); } }
            @media (prefers-reduced-motion: reduce) {
                #app-page-loader .spinner-border { animation-duration: 1.5s !important; }
            }
        `;
        document.head.appendChild(style);
    }

    function createLoader() {
        const host = document.getElementById('kt_post');
        if (!host) return;

        if (!loader || !host.contains(loader)) {
            loader = document.createElement('div');
            loader.id = 'app-page-loader';
            loader.className = 'page-loader flex-column';
            loader.setAttribute('role', 'status');
            loader.setAttribute('aria-live', 'polite');
            loader.setAttribute('aria-hidden', 'true');

            const spinner = document.createElement('span');
            spinner.className = 'spinner-border text-primary';
            spinner.setAttribute('aria-hidden', 'true');

            message = document.createElement('span');
            message.className = 'fs-6 fw-semibold';
            message.textContent = config.text;

            loader.append(spinner, message);
            host.appendChild(loader);
        } else {
            message = loader.querySelector('span:last-child');
        }
    }

    function isVisible() {
        return manualVisible || (config.ajax && pendingRequests > 0);
    }

    function render() {
        createLoader();
        if (!loader) return;

        const visible = isVisible();
        loader.classList.toggle('is-visible', visible);
        loader.setAttribute('aria-hidden', String(!visible));

        const host = document.getElementById('kt_post');
        if (host) host.classList.toggle('page-loader-active', visible);
    }

    function clearShowTimer() {
        if (showTimer !== null) {
            window.clearTimeout(showTimer);
            showTimer = null;
        }
    }

    function isInternalNavigation(anchor) {
        if (!anchor || (anchor.target && anchor.target.toLowerCase() !== '_self') ||
            anchor.hasAttribute('download')) return false;

        const href = anchor.getAttribute('href');
        if (!href || href === '#' || href.startsWith('#') ||
            href.toLowerCase().startsWith('javascript:')) return false;

        let destination;
        try { destination = new URL(anchor.href, window.location.href); }
        catch (_) { return false; }

        if (destination.origin !== window.location.origin) return false;

        return destination.pathname !== window.location.pathname ||
            destination.search !== window.location.search;
    }

    function bindNavigation() {
        $(document)
            .off('click.appPageLoaderNavigation')
            .on('click.appPageLoaderNavigation', 'a[href]', function (event) {
                if (event.isDefaultPrevented() || event.ctrlKey || event.metaKey ||
                    event.shiftKey || event.altKey ||
                    (typeof event.which === 'number' && event.which !== 1)) return;

                if (isInternalNavigation(this)) api.show('در حال بارگذاری صفحه...');
            })
            .off('submit.appPageLoaderNavigation')
            .on('submit.appPageLoaderNavigation', 'form', function (event) {
                const target = (this.target || '').toLowerCase();
                if (event.isDefaultPrevented() ||
                    (target && target !== '_self') ||
                    this.hasAttribute('data-page-loader-ignore')) return;
                if ($(this).attr('data-ajax') === 'true') return;
                api.show('در حال پردازش درخواست...');
            });
    }

    const api = {
        init: function (options) {
            Object.assign(config, options || {});
            createLoader();
            if (message) message.textContent = config.text;

            if (config.ajax) this.bindAjax();
            else {
                $(document).off('.appPageLoaderAjax');
                pendingRequests = 0;
                clearShowTimer();
            }

            render();
            return this;
        },

        show: function (text) {
            clearShowTimer();
            if (typeof text === 'string') this.setText(text);
            manualVisible = true;
            render();
            return this;
        },

        hide: function () {
            manualVisible = false;
            render();
            return this;
        },

        setText: function (text) {
            createLoader();
            config.text = String(text);
            if (message) message.textContent = config.text;
            return this;
        },

        bindAjax: function () {
            $(document)
                .off('.appPageLoaderAjax')
                .on('ajaxSend.appPageLoaderAjax', function () {
                    pendingRequests++;
                    clearShowTimer();
                    showTimer = window.setTimeout(function () {
                        showTimer = null;
                        if (config.ajax && pendingRequests > 0) render();
                    }, Math.max(0, Number(config.delay) || 0));
                })
                .on('ajaxComplete.appPageLoaderAjax', function () {
                    pendingRequests = Math.max(0, pendingRequests - 1);
                    if (pendingRequests === 0) {
                        clearShowTimer();
                        render();
                    }
                });
            return this;
        }
    };

    window.PageLoader = api;

    function initialize() {
        injectStyles();
        createLoader();
        bindNavigation();
        render();

        $(window).off('pageshow.appPageLoader').on('pageshow.appPageLoader', function () {
            api.hide();
        });
    }

    if (document.readyState === 'loading')
        document.addEventListener('DOMContentLoaded', initialize, { once: true });
    else initialize();

})(window, document, window.jQuery);
