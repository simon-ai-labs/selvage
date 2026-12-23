% =============================================================================
%  simonailabs.cls  -  Dokumentenbogen der Simon AI Labs
%  Visuelle Identität nach wwwroot/marketplace/portal.css (Deep Navy, Kupfer,
%  Ivory, Inter). Eine Klasse für alle Produktdokumente, deutsch und englisch:
%    \documentclass{simonailabs}            deutsch (Standard)
%    \documentclass[english]{simonailabs}   englisch
%  Gebaut wird zentral mit  node datasheets/build.mjs  (LuaLaTeX).
% =============================================================================
\NeedsTeXFormat{LaTeX2e}
\ProvidesClass{simonailabs}[2026/12/04 v1.1 Simon AI Labs Dokumentenbogen]

\newif\iflabs@sectionnewpage \labs@sectionnewpagetrue
\DeclareOption{compact}{\labs@sectionnewpagefalse}
\newif\iflabs@english
\DeclareOption{english}{\labs@englishtrue}
\DeclareOption{german}{\labs@englishfalse}
\DeclareOption*{\PassOptionsToClass{\CurrentOption}{article}}
\ProcessOptions\relax
\LoadClass[a4paper,10pt]{article}

% ---- Engine, Sprache, Schrift -----------------------------------------------
\RequirePackage{iftex}
\RequireLuaTeX
\RequirePackage{fontspec}
% \labs@L{<deutsch>}{<englisch>} wählt den Text der Dokumentsprache
\iflabs@english
  \RequirePackage[english]{babel}
  \newcommand\labs@L[2]{#2}
\else
  \RequirePackage[ngerman]{babel}
  \newcommand\labs@L[2]{#1}
\fi
\RequirePackage[autostyle=true, german=quotes]{csquotes}
\RequirePackage[table]{xcolor}

\setmainfont{Inter}[
  Extension      = .otf,
  UprightFont    = *-Regular,
  BoldFont       = *-SemiBold,
  ItalicFont     = *-Italic,
  BoldItalicFont = *-SemiBoldItalic,
  Numbers        = Lining]
\setsansfont{Inter}[
  Extension = .otf, UprightFont = *-Regular, BoldFont = *-SemiBold,
  ItalicFont = *-Italic, BoldItalicFont = *-SemiBoldItalic]
% Consolas ist nicht frei verfügbar; ohne sie wird Liberation Mono verwendet.
\IfFontExistsTF{Consolas}
  {\setmonofont{Consolas}[Scale=MatchLowercase, BoldFont={Consolas Bold}]}
  {\setmonofont{Liberation Mono}[Scale=MatchLowercase]}
\newfontfamily\labs@light{Inter-Light.otf}
\newfontfamily\labs@medium{Inter-Medium.otf}
\newfontfamily\labs@semibold{Inter-SemiBold.otf}[BoldFont=Inter-Bold.otf]
\newfontfamily\labs@wordmark{Inter-SemiBold.otf}[LetterSpace=26]
\newfontfamily\labs@tagline{Inter-SemiBold.otf}[LetterSpace=40]
\newfontfamily\labs@eyebrowfont{Inter-Bold.otf}[LetterSpace=18]
\newfontfamily\labs@display{Inter-SemiBold.otf}[LetterSpace=-1.5, WordSpace=1.2]

% ---- Farben (Design-Tokens der Website) -------------------------------------
\definecolor{labsnavy}{HTML}{0B1324}      % --deep-navy
\definecolor{labssteel}{HTML}{1B2A44}     % --steel-navy
\definecolor{labsslate}{HTML}{243A5A}     % --slate-blue
\definecolor{labscopper}{HTML}{B87333}    % --copper
\definecolor{labscopperlight}{HTML}{D4935C}% --copper-light
\definecolor{labscopperhigh}{HTML}{F1B179}% Logo-Verlauf hell
\definecolor{labscopperdark}{HTML}{8E4F28}% Logo-Verlauf dunkel
\definecolor{labsivory}{HTML}{F5F6F7}     % --ivory
\definecolor{labsmuted}{HTML}{8B94A5}     % --muted
\definecolor{labsline}{HTML}{26344E}      % --line
\definecolor{labsdeep}{HTML}{070D19}      % body background
\definecolor{labsbar}{HTML}{080E1A}       % holding bar
\definecolor{labsfooter}{HTML}{060B14}    % footer
\definecolor{labsgreen}{HTML}{8FD1A6}     % .status-active
\definecolor{labsgreendark}{HTML}{2F7A4F}
\definecolor{labsred}{HTML}{B4473A}
% Ableitungen für weiße Druckseiten
\definecolor{labsink}{HTML}{1B2A44}       % Fließtext
\definecolor{labssubtle}{HTML}{5B6577}    % Sekundärtext
\definecolor{labsrule}{HTML}{D9DEE6}      % Haarlinien
\definecolor{labspanel}{HTML}{F4F6F9}     % Kartenhintergrund
\definecolor{labsrow}{HTML}{F7F8FA}       % Tabellen-Zebra
\definecolor{labscopperwash}{HTML}{FBF4EE}% Kupfer-Hinweisfläche

\AtBeginDocument{\color{labsink}}

% ---- Seitenaufbau -----------------------------------------------------------
\RequirePackage[a4paper, top=33mm, bottom=27mm, left=22mm, right=22mm,
  headheight=0pt, headsep=0pt, footskip=0pt]{geometry}
\RequirePackage{graphicx}
\graphicspath{{assets/}}
\RequirePackage{tikz}
\usetikzlibrary{calc, positioning, arrows.meta, shapes.geometric, fit, backgrounds, fadings}
\tikzfading[name=labsglow, inner color=transparent!0, outer color=transparent!100]
\RequirePackage{lastpage}
\RequirePackage{microtype}
\RequirePackage{etoolbox}
\RequirePackage{titlesec}
\RequirePackage{titletoc}
\RequirePackage{enumitem}
\RequirePackage{tabularx}
\RequirePackage{booktabs}
\RequirePackage{array}
\RequirePackage{amsmath}
\RequirePackage[most]{tcolorbox}
\RequirePackage{listings}
\PassOptionsToPackage{obeyspaces,spaces}{url}
\RequirePackage[hyphens]{xurl}
\RequirePackage{hyperref}

\setlength{\parindent}{0pt}
\setlength{\parskip}{0.55em plus 0.15em}
\linespread{1.12}
\setlength{\emergencystretch}{2em}
\raggedbottom

% ---- Dokument-Metadaten ----------------------------------------------------
\newcommand\labs@doctitle{Dokument}
\newcommand\labs@docsubtitle{}
\newcommand\labs@doceyebrow{Simon AI Labs}
\newcommand\labs@docversion{1.0}
\newcommand\labs@docdate{\today}
\newcommand\labs@docstatus{\labs@L{Freigegeben}{Released}}
\newcommand\labs@docclass{\labs@L{Öffentlich}{Public}}
\newcommand\labs@docshort{Dokument}
\newcommand\doctitle[1]{\renewcommand\labs@doctitle{#1}}
\newcommand\docsubtitle[1]{\renewcommand\labs@docsubtitle{#1}}
\newcommand\doceyebrow[1]{\renewcommand\labs@doceyebrow{#1}}
\newcommand\docversion[1]{\renewcommand\labs@docversion{#1}}
\newcommand\docdate[1]{\renewcommand\labs@docdate{#1}}
\newcommand\docstatus[1]{\renewcommand\labs@docstatus{#1}}
\newcommand\docclassification[1]{\renewcommand\labs@docclass{#1}}
\newcommand\docshort[1]{\renewcommand\labs@docshort{#1}}

% ---- Wortmarke --------------------------------------------------------------
% \labswordmark{<Größe Wortmarke>}{<Größe Claim>}{<Farbe Text>}
\newcommand\labswordmark[3]{%
  \vbox{\offinterlineskip
    \hbox{\labs@wordmark\fontsize{#1}{#1}\selectfont
      \textcolor{#3}{SIMON}\hspace{0.32em}\textcolor{labscopper}{AI}\hspace{0.32em}\textcolor{#3}{LABS}}%
    \vskip 0.62em
    \hbox{\labs@tagline\fontsize{#2}{#2}\selectfont\textcolor{labscopper}{RESEARCH. ENGINEERING. DISCOVERY.}}}}

% Vollständiges Logo: Hex-Marke, Kupfer-Trennlinie, Wortmarke
% \labslogo{<Höhe Marke>}{<Größe Wortmarke>}{<Größe Claim>}{<Farbe Text>}
\newcommand\labslogo[4]{%
  \begin{tikzpicture}[baseline=(m.center)]
    \node[inner sep=0pt] (m) {\includegraphics[height=#1]{labs-mark.png}};
    \draw[labscopper, opacity=.6, line width=.9pt]
      ([xshift=0.42*#1]m.north east) -- ([xshift=0.42*#1]m.south east);
    \node[anchor=west, inner sep=0pt] at ([xshift=0.78*#1]m.east) {\labswordmark{#2}{#3}{#4}};
  \end{tikzpicture}}

% ---- Eyebrow (Kupfer-Kicker wie .eyebrow) -----------------------------------
\newcommand\labseyebrow[1]{{\labs@eyebrowfont\fontsize{7.2}{9}\selectfont\color{labscopper}\MakeUppercase{#1}}}

% ---- Hintergrund: Kopf- und Fußbereich --------------------------------------
\newif\iflabs@cover
\newif\iflabs@plainframe \labs@plainframetrue

\newcommand\labs@pageframe{%
  \begin{tikzpicture}[remember picture, overlay]
    % Kopfband
    \fill[labsnavy] (current page.north west) rectangle ([yshift=-19mm]current page.north east);
    \fill[labsnavy] ([yshift=-19mm]current page.north west) rectangle ([yshift=-21mm]current page.north east);
    % Kupfer-Verlaufslinie
    \shade[left color=labscopperhigh, right color=labscopperdark, middle color=labscopper]
      ([yshift=-19mm]current page.north west) rectangle ([yshift=-19.7mm]current page.north east);
    \fill[white] ([yshift=-19.7mm]current page.north west) rectangle ([yshift=-21.5mm]current page.north east);
    % Logo
    \node[anchor=west, inner sep=0pt] at ([xshift=22mm, yshift=-9.6mm]current page.north west)
      {\labslogo{10.5mm}{10pt}{4.6pt}{labsivory}};
    % Dokumenttitel rechts
    \node[anchor=east, inner sep=0pt, align=right] at ([xshift=-22mm, yshift=-9.4mm]current page.north east)
      {{\labs@semibold\fontsize{8.2}{10}\selectfont\color{labsivory}\labs@docshort}\\[1.2mm]
       {\labs@eyebrowfont\fontsize{5.6}{7}\selectfont\color{labsmuted}\MakeUppercase{\labs@doceyebrow}}};
    % Fußzeile
    \draw[labsrule, line width=.5pt]
      ([xshift=22mm, yshift=17mm]current page.south west) -- ([xshift=-22mm, yshift=17mm]current page.south east);
    \node[anchor=west, inner sep=0pt] at ([xshift=22mm, yshift=11mm]current page.south west)
      {\includegraphics[height=4.2mm]{labs-mark.png}\hspace{2.4mm}%
       {\fontsize{7}{9}\selectfont\color{labssubtle}\textcopyright\ 2026 Simon AI Labs \textperiodcentered\ A division of Simon AI Enterprise}};
    \node[anchor=east, inner sep=0pt] at ([xshift=-22mm, yshift=11mm]current page.south east)
      {\fontsize{7}{9}\selectfont\color{labsmuted}Version \labs@docversion\ \textperiodcentered\ \labs@docdate\ \textperiodcentered\ \labs@docclass
       \hspace{5mm}\color{labssubtle}\labs@L{Seite}{Page} \textbf{\color{labsink}\thepage}\ \labs@L{von}{of} \pageref*{LastPage}};
  \end{tikzpicture}}

% Raster wie main::before der Website, nach unten ausgeblendet
\newcommand\labs@grid[1]{% #1 = Höhe des Rasterbereichs in mm
  \foreach \row in {0,...,#1} {
    \pgfmathsetmacro\op{0.11*(1-\row/#1)}
    \draw[labsmuted, opacity=\op, line width=.35pt]
      ([yshift=-\row*12mm]current page.north west) -- ([yshift=-\row*12mm]current page.north east);
    \foreach \col in {0,...,18} {
      \draw[labsmuted, opacity=\op, line width=.35pt]
        ([xshift=\col*12mm, yshift=-\row*12mm]current page.north west) -- ++(0,-12mm);
    }
  }}

\newcommand\labs@coverframe{%
  \begin{tikzpicture}[remember picture, overlay]
    \fill[labsnavy] (current page.south west) rectangle (current page.north east);
    \labs@grid{14}
    % Holding bar
    \fill[labsbar] (current page.north west) rectangle ([yshift=-8mm]current page.north east);
    \draw[labscopperlight, opacity=.25, line width=.5pt]
      ([yshift=-8mm]current page.north west) -- ([yshift=-8mm]current page.north east);
    \node[anchor=west, inner sep=0pt] at ([xshift=22mm, yshift=-4mm]current page.north west)
      {\fontsize{6.8}{8}\selectfont\color{labsmuted}\addfontfeature{LetterSpace=6}Simon AI Labs \textperiodcentered\ Research Division};
    \node[anchor=east, inner sep=0pt] at ([xshift=-22mm, yshift=-4mm]current page.north east)
      {\fontsize{6.8}{8}\selectfont\color{labsmuted}\addfontfeature{LetterSpace=6}Simon AI Enterprise\ \textrm{›}};
    % Footer-Band
    \fill[labsfooter] (current page.south west) rectangle ([yshift=17mm]current page.south east);
    \draw[labsline, line width=.6pt] ([yshift=17mm]current page.south west) -- ([yshift=17mm]current page.south east);
    \node[anchor=west, inner sep=0pt] at ([xshift=22mm, yshift=8.5mm]current page.south west)
      {\includegraphics[height=6mm]{labs-mark.png}\hspace{3mm}%
       {\fontsize{7.4}{9}\selectfont\color{labsmuted}\textcopyright\ 2026 Simon AI Labs \textperiodcentered\ A division of Simon AI Enterprise}};
    \node[anchor=east, inner sep=0pt] at ([xshift=-22mm, yshift=8.5mm]current page.south east)
      {\fontsize{7.4}{9}\selectfont\color{labscopperlight}simon-ai-enterprise.de};
  \end{tikzpicture}}

\AddToHook{shipout/background}{%
  \iflabs@cover\labs@coverframe\else\iflabs@plainframe\labs@pageframe\fi\fi}
\pagestyle{empty}

% ---- Titelseite -------------------------------------------------------------
% \labscover{<Lead-Text>}{<Metadaten-Zellen>}
\newcommand\labs@metacell[2]{%
  \begin{minipage}[t]{.5\linewidth}
    {\labs@eyebrowfont\fontsize{6.2}{8}\selectfont\color{labscopperlight}\MakeUppercase{#1}}\\[1.2mm]
    {\fontsize{9.4}{12}\selectfont\color{labsivory}#2}
  \end{minipage}}
\newcommand\labscover[2]{%
  \global\labs@covertrue
  \thispagestyle{empty}
  \begin{tikzpicture}[remember picture, overlay]
    \node[anchor=north west, inner sep=0pt] at ([xshift=22mm, yshift=-24mm]current page.north west)
      {\labslogo{19mm}{17pt}{7.4pt}{labsivory}};
    \node[anchor=north west, inner sep=0pt, text width=150mm] at ([xshift=22mm, yshift=-92mm]current page.north west)
      {\labseyebrow{\labs@doceyebrow}\par\vspace{5mm}
       {\labs@display\fontsize{40}{43}\selectfont\raggedright\spaceskip=.3em\relax\color{labsivory}\labs@doctitle\par}
       \vspace{5mm}
       {\labs@light\fontsize{16}{21}\selectfont\color{labsivory}\labs@docsubtitle\par}
       \vspace{3mm}
       {\color{labscopper}\rule{22mm}{1.4pt}}\par\vspace{6mm}
       \begin{minipage}{128mm}\fontsize{10.4}{16}\selectfont\color{labsivory!82!labsnavy}#1\end{minipage}};
    \node[anchor=south west, inner sep=0pt] at ([xshift=22mm, yshift=30mm]current page.south west)
      {\begin{tcolorbox}[enhanced, width=166mm, arc=4mm, boxrule=.6pt,
          colframe=labscopperlight!30!labsnavy, colback=labssteel!70!labsnavy,
          left=7mm, right=7mm, top=6mm, bottom=6mm]
         #2
       \end{tcolorbox}};
  \end{tikzpicture}
  \null\clearpage
  \global\labs@coverfalse}
% Basis-URL in einer Metadaten-Zelle: Festbreitenschrift, die in die halbe Kartenbreite passt
% Eine Adresse in der Metadaten-Karte: einzeilig, und ein langer Host wird so weit verkleinert,
% dass er in seine Zelle passt statt in die Nachbarzelle zu laufen.
\newsavebox\labs@urlbox
\newcommand\coverurl[1]{%
  \sbox\labs@urlbox{\ttfamily\fontsize{6.8}{10}\selectfont #1}%
  \ifdim\wd\labs@urlbox>.92\linewidth
    \resizebox{.92\linewidth}{!}{\usebox\labs@urlbox}%
  \else\usebox\labs@urlbox\fi}
\newcommand\covermeta[4]{\labs@metacell{#1}{#2}\labs@metacell{#3}{#4}\par\vspace{4.5mm}}

% ---- Überschriften ----------------------------------------------------------
\newcommand\labs@twodigit[1]{\ifnum#1<10 0\fi#1}
\titleformat{\section}[display]
  {\normalfont}
  {\labseyebrow{\labs@L{Kapitel}{Chapter}\ \labs@twodigit{\arabic{section}}}}
  {2.2mm}
  {\labs@display\fontsize{21}{25}\selectfont\color{labsnavy}}
  [\vspace{2.6mm}{\color{labscopper}\rule{18mm}{1.3pt}}]
\titleformat{name=\section, numberless}[display]
  {\normalfont}{}{0pt}
  {\labs@display\fontsize{21}{25}\selectfont\color{labsnavy}}
  [\vspace{2.6mm}{\color{labscopper}\rule{18mm}{1.3pt}}]
\titlespacing*{\section}{0pt}{0pt}{7mm}
\titleformat{\subsection}
  {\labs@semibold\fontsize{12.6}{16}\selectfont\color{labsnavy}}
  {\textcolor{labscopper}{\thesubsection}}{3.2mm}{}
\titlespacing*{\subsection}{0pt}{6.5mm}{2.2mm}
\titleformat{\subsubsection}
  {\labs@semibold\fontsize{10.6}{14}\selectfont\color{labsslate}}
  {}{0pt}{}
\titlespacing*{\subsubsection}{0pt}{4.2mm}{1.2mm}
\titleformat{\paragraph}[runin]
  {\labs@semibold\color{labsnavy}}{}{0pt}{}[\hspace{.6em}]
\iflabs@sectionnewpage
  \pretocmd{\section}{\clearpage}{}{}
\fi

% ---- Inhaltsverzeichnis -----------------------------------------------------
\setcounter{tocdepth}{2}
\titlecontents{section}[10mm]
  {\vspace{2.6mm}\labs@semibold\fontsize{10.4}{13}\selectfont\color{labsnavy}}
  {\contentslabel[\textcolor{labscopper}{\labs@twodigit{\thecontentslabel}}]{10mm}}
  {}
  {\titlerule*[0.6pc]{\textcolor{labsrule}{.}}\contentspage}
\titlecontents{subsection}[20mm]
  {\vspace{.4mm}\fontsize{9.2}{12}\selectfont\color{labsink}}
  {\contentslabel[\textcolor{labssubtle}{\thecontentslabel}]{10mm}}
  {}
  {\titlerule*[0.6pc]{\textcolor{labsrule}{.}}\textcolor{labssubtle}{\contentspage}}
\iflabs@english
  \addto\captionsenglish{\renewcommand\contentsname{Contents}}
\else
  \addto\captionsngerman{\renewcommand\contentsname{Inhalt}}
\fi

% ---- Listen -----------------------------------------------------------------
\setlist{itemsep=.25em, topsep=.35em, parsep=0pt}
\setlist[itemize,1]{label={\textcolor{labscopper}{\rule[.28em]{.42em}{.42em}}}, leftmargin=1.3em}
\setlist[itemize,2]{label={\textcolor{labsmuted}{--}}, leftmargin=1.2em}
\newcommand\labs@twod[1]{\ifnum#1<10 0\fi\number#1}
\newcommand\labstwod[1]{\expandafter\labs@twod\csname c@#1\endcsname}
\AddEnumerateCounter{\labstwod}{\labs@twod}{00}
\setlist[enumerate,1]{label={\labs@eyebrowfont\fontsize{7.4}{9}\selectfont\color{labscopper}\labstwod*}, leftmargin=2.1em}
\newlist{steps}{enumerate}{1}
\setlist[steps]{label={\labs@eyebrowfont\fontsize{7.6}{9}\selectfont\color{labscopper}\labstwod*}, leftmargin=2.4em, itemsep=.5em}

% ---- Inline-Elemente --------------------------------------------------------
\urlstyle{tt}
\newcommand\labs@codesize{}
\DeclareUrlCommand\code{\def\UrlFont{\ttfamily\labs@codesize\color{labscopperdark}}}
\DeclareUrlCommand\fpath{\def\UrlFont{\ttfamily\color{labsslate}}}
\newcommand\term[1]{\textbf{\color{labsnavy}#1}}
\newcommand\bt[1]{\textcolor{labscopperdark}{\labs@medium\fontsize{8.6}{10}\selectfont #1}}
\newcommand\pill[2][labscopper]{\tcbox[on line, arc=1.6mm, boxrule=0pt, colback=#1, left=1.4mm, right=1.4mm, top=.3mm, bottom=.3mm]{\labs@eyebrowfont\fontsize{6.4}{7}\selectfont\color{labsnavy}\MakeUppercase{#2}}}
\newcommand\statuspill[1]{\tcbox[on line, arc=1.6mm, boxrule=.5pt, colframe=labsrule, colback=white, left=1.3mm, right=1.3mm, top=.2mm, bottom=.2mm]{\ttfamily\fontsize{7.6}{8}\selectfont\color{labsink}#1}}

% ---- Endpunkt-Leiste --------------------------------------------------------
% \apiroute{METHOD}{/pfad}{Statuscodes}
\newcommand\hex[1]{\texttt{\color{labscopperdark}\##1}}
\newcommand\apiroute[3]{%
  \par\vspace{1mm}%
  \begin{tcolorbox}[enhanced, arc=2.4mm, boxrule=0pt, colback=labsnavy,
      left=3mm, right=4mm, top=2.4mm, bottom=2.4mm]
    \tcbox[on line, arc=1.4mm, boxrule=0pt, colback=labscopper, left=2mm, right=2mm, top=.6mm, bottom=.6mm]
      {\labs@eyebrowfont\fontsize{7.4}{8}\selectfont\color{labsnavy}#1}%
    \hspace{3mm}{\ttfamily\fontsize{10.4}{12}\selectfont\color{labsivory}#2}%
    \hfill{\fontsize{7.4}{9}\selectfont\color{labsmuted}#3}
  \end{tcolorbox}\par\vspace{1mm}}

% ---- Hinweis zur Einordnung ---------------------------------------------------
% Steht in jedem Dokument an derselben Stelle und im selben Wortlaut: direkt nach der Titelseite,
% unter der Überschrift des Inhaltsverzeichnisses. Die Klasse setzt ihn selbst, ein Dokument
% schreibt ihn nicht.
\newcommand\labsdisclaimer{%
  \begin{labsnote}[\labs@L{Zur Einordnung}{About this document}]
  \labs@L{%
    Dieses Dokument dient der technischen Orientierung und ist kein rechtsverbindliches Dokument.
    Die Services werden laufend weiterentwickelt; der tatsächliche Stand eines Service kann
    deshalb von dieser Beschreibung abweichen. Maßgeblich sind die AGB und die jeweils aktuelle
    interaktive Referenz des Service unter \code{/docs}.}{%
    This document is provided for technical orientation and is not a legally binding document.
    The services are developed continuously, so the actual state of a service may differ from
    this description. The General Terms and Conditions and the current interactive reference of
    the service at \code{/docs} are authoritative.}
  \end{labsnote}}
\AtBeginDocument{%
  \renewcommand\tableofcontents{\section*{\contentsname}\labsdisclaimer\vspace{2mm}\@starttoc{toc}}}

% ---- Karten und Hinweise ----------------------------------------------------
\newtcolorbox{labsnote}[1][\labs@L{Hinweis}{Note}]{enhanced, breakable, arc=0mm, boxrule=0pt,
  colback=labscopperwash, borderline west={2.4pt}{0pt}{labscopper},
  left=4.5mm, right=4mm, top=3mm, bottom=3mm, before skip=4mm, after skip=4mm,
  fontupper=\fontsize{9.4}{14}\selectfont,
  before upper={\labseyebrow{#1}\par\vspace{1.2mm}}}
\newtcolorbox{labsinfo}[1][Information]{enhanced, breakable, arc=0mm, boxrule=0pt,
  colback=labspanel, borderline west={2.4pt}{0pt}{labsslate},
  left=4.5mm, right=4mm, top=3mm, bottom=3mm, before skip=4mm, after skip=4mm,
  fontupper=\fontsize{9.4}{14}\selectfont,
  before upper={{\labs@eyebrowfont\fontsize{7.2}{9}\selectfont\color{labsslate}\MakeUppercase{#1}}\par\vspace{1.2mm}}}
\newtcolorbox{labswarn}[1][\labs@L{Wichtig}{Important}]{enhanced, breakable, arc=0mm, boxrule=0pt,
  colback=labsred!6, borderline west={2.4pt}{0pt}{labsred},
  left=4.5mm, right=4mm, top=3mm, bottom=3mm, before skip=4mm, after skip=4mm,
  fontupper=\fontsize{9.4}{14}\selectfont,
  before upper={{\labs@eyebrowfont\fontsize{7.2}{9}\selectfont\color{labsred}\MakeUppercase{#1}}\par\vspace{1.2mm}}}
\newtcolorbox{labscard}[1]{enhanced, breakable, arc=3mm, boxrule=.6pt,
  colframe=labsrule, colback=white, left=5mm, right=5mm, top=4mm, bottom=4mm,
  before skip=3mm, after skip=3mm, fontupper=\fontsize{9.4}{14}\selectfont,
  before upper={{\labs@semibold\fontsize{10.6}{13}\selectfont\color{labsnavy}#1}\par\vspace{1.2mm}}}
% Dunkle Karte wie .auth-card
\newtcolorbox{labsdarkcard}[1]{enhanced, arc=3mm, boxrule=.6pt,
  colframe=labscopperlight!35!labsnavy, colback=labssteel, left=5mm, right=5mm, top=4mm, bottom=4mm,
  before skip=3mm, after skip=3mm, fontupper=\fontsize{9.4}{14}\selectfont\color{labsivory!86!labssteel},
  before upper={{\labs@eyebrowfont\fontsize{7.2}{9}\selectfont\color{labscopperlight}\MakeUppercase{#1}}\par\vspace{1.6mm}}}

% Kennzahl-Kachel: \statbox{Wert}{Beschriftung}
\newcommand\statbox[2]{%
  \begin{tcolorbox}[enhanced, arc=2.4mm, boxrule=.6pt, colframe=labsrule, colback=white,
      left=3.5mm, right=3mm, top=3mm, bottom=3mm, width=\linewidth, nobeforeafter, equal height group=stats]
    \raggedright
    {\labs@display\fontsize{19}{22}\selectfont\color{labsnavy}#1}\par\vspace{1.4mm}
    {\fontsize{7.8}{10.5}\selectfont\color{labssubtle}#2}
  \end{tcolorbox}}

% ---- Tabellen ---------------------------------------------------------------
\newcolumntype{L}{>{\raggedright\arraybackslash}X}
\newcolumntype{P}[1]{>{\raggedright\arraybackslash}p{#1}}
\newcommand\thc[1]{\textcolor{labsivory}{\labs@eyebrowfont\fontsize{6.6}{8}\selectfont\MakeUppercase{#1}}}
\newcommand\labsheadrow{\rowcolor{labsnavy}}
\RequirePackage{xltabular}
\newenvironment{labstable}[1]
  {\par\vspace{1mm}\fontsize{8.8}{12}\selectfont
   \renewcommand\labs@codesize{\fontsize{7.9}{10}\selectfont}%
   \renewcommand\arraystretch{1.45}\setlength\tabcolsep{2.6mm}
   \setlength\LTpre{1mm}\setlength\LTpost{1mm}
   \rowcolors{2}{white}{labsrow}\arrayrulecolor{labsrule}
   \xltabular{\linewidth}{#1}}
  {\endxltabular\par\vspace{1mm}}

% ---- Quelltext --------------------------------------------------------------
\lstdefinelanguage{json}{
  morestring=[b]", stringstyle=\color{labscopperlight},
  literate=
    {:}{{\textcolor{labsmuted}{:}}}1 {,}{{\textcolor{labsmuted}{,}}}1
    {\{}{{\textcolor{labsmuted}{\{}}}1 {\}}{{\textcolor{labsmuted}{\}}}}1
    {[}{{\textcolor{labsmuted}{[}}}1 {]}{{\textcolor{labsmuted}{]}}}1
    {true}{{\textcolor{labsgreen}{true}}}4 {false}{{\textcolor{labsgreen}{false}}}5
    {null}{{\textcolor{labsgreen}{null}}}4}
\lstdefinelanguage{http}{
  morekeywords={GET,POST,PUT,DELETE,HTTP},
  keywordstyle=\color{labscopperlight}\bfseries,
  morecomment=[l]{\#}, commentstyle=\color{labsmuted}\itshape}
\lstdefinelanguage{shell}{
  morekeywords={curl,base64,jq},
  keywordstyle=\color{labscopperlight}\bfseries,
  morestring=[b]", morestring=[b]', stringstyle=\color{labsgreen},
  morecomment=[l]{\#}, commentstyle=\color{labsmuted}\itshape}
\lstset{
  basicstyle=\ttfamily\fontsize{8.2}{11.4}\selectfont\color{labsivory!90!labsnavy},
  columns=fullflexible, keepspaces=true, showstringspaces=false,
  breaklines=true, breakatwhitespace=false,
  postbreak=\mbox{\textcolor{labscopper}{$\hookrightarrow$}\space},
  upquote=true, tabsize=2, extendedchars=true,
  literate={ä}{{\"a}}1 {ö}{{\"o}}1 {ü}{{\"u}}1 {Ä}{{\"A}}1 {Ö}{{\"O}}1 {Ü}{{\"U}}1 {ß}{{\ss}}1 {€}{{\euro}}1}
\newtcblisting{codeblock}[2][]{enhanced, listing only, arc=2.4mm, boxrule=0pt,
  colback=labsnavy, left=4.5mm, right=4mm, top=3mm, bottom=3mm,
  before skip=3mm, after skip=4mm,
  listing options={language=#2, #1},
  overlay={\draw[labscopper, line width=1.6pt] (frame.north west) ++(4.5mm,0) -- ++(14mm,0);}}
\newtcblisting{codeblockt}[3][]{enhanced, listing only, arc=2.4mm, boxrule=0pt,
  colback=labsnavy, left=4.5mm, right=4mm, top=7.5mm, bottom=3mm,
  before skip=3mm, after skip=4mm,
  listing options={language=#2, #1},
  overlay={\node[anchor=north west, inner sep=0pt] at ([xshift=4.5mm, yshift=-3mm]frame.north west)
     {{\labs@eyebrowfont\fontsize{6.2}{7}\selectfont\color{labscopperlight}\MakeUppercase{#3}}};
     \draw[labsline, line width=.5pt] ([xshift=4.5mm, yshift=-6mm]frame.north west) -- ([xshift=-4mm, yshift=-6mm]frame.north east);}}

% ---- Diagramm-Stile ---------------------------------------------------------
\tikzset{
  labsbox/.style={draw=labsrule, fill=white, rounded corners=2mm, line width=.6pt,
    minimum height=11mm, align=center, font=\fontsize{8.4}{10.5}\selectfont\color{labsink},
    inner xsep=3mm},
  labsdark/.style={draw=labscopperlight!35!labsnavy, fill=labsnavy, rounded corners=2mm, line width=.6pt,
    minimum height=11mm, align=center, font=\fontsize{8.4}{10.5}\selectfont\color{labsivory},
    inner xsep=3mm},
  labsaccent/.style={draw=labscopper, fill=labscopperwash, rounded corners=2mm, line width=.7pt,
    minimum height=11mm, align=center, font=\fontsize{8.4}{10.5}\selectfont\color{labsink},
    inner xsep=3mm},
  labsarrow/.style={-{Stealth[length=2.2mm, width=1.8mm]}, line width=.8pt, color=labscopper},
  labsthin/.style={-{Stealth[length=1.8mm, width=1.5mm]}, line width=.6pt, color=labsmuted},
  labsgroup/.style={draw=labsrule, dashed, rounded corners=3mm, line width=.6pt, inner sep=4mm},
  labslabel/.style={font=\labs@eyebrowfont\fontsize{6.2}{7}\selectfont\color{labscopper}, inner sep=1mm},
}
\newcommand\diagramlabel[1]{\labs@eyebrowfont\fontsize{6.2}{7}\selectfont\MakeUppercase{#1}}

% ---- Abbildungen ------------------------------------------------------------
\RequirePackage{caption}
\captionsetup{font={small, color=labssubtle}, labelfont={bf, color=labsnavy}, labelsep=period, skip=3mm}

% ---- Hyperref ---------------------------------------------------------------
\hypersetup{colorlinks=true, linkcolor=labsink, urlcolor=labscopperdark, citecolor=labscopperdark,
  pdfcreator={Simon AI Labs Dokumentenbogen}, bookmarksnumbered=true}
\AtBeginDocument{\hypersetup{pdftitle={\labs@docshort}, pdfsubject={\labs@docsubtitle},
  pdfauthor={Simon AI Labs}}}

\endinput
