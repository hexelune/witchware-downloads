// Vector artwork for the remastered orders HUD. This compiler runs
// during the developer build only. Its inputs are paths in the original UV
// layout, never a bitmap from the player's files. The game decides which
// assets are eligible, and controls UVs, active colour, fade and position.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Collections.Generic;

internal sealed class WitchOrders : WitchCanvas {
    const int size=512, oversample=4;
    static void Arrow() {
        const string neck="237 122 L317 122 316 146 Q315 154 311 154 L242 154 Q238 154 237 148 Z";
        const string depth="205 70 L213 62 342 62 348 70 345 85 Q344 92 339 92 L215 92 Q209 92 208 85 Z";
        const string face="207 66 L273 14 Q276 12 280 14 L345 66 Q349 68 348 72 L317 72 317 134 Q317 139 312 139 L241 139 Q237 139 237 134 L237 72 205 72 Q204 68 207 66 Z";
        Metal(depth,279,67,279,94,"8e949f 56606b 303840 1c242c");
        Stroke(depth,"171e28",2);
        Metal(neck,276,127,276,156,"293541 636b78 434e5a 29323c 161d24");
        Stroke(neck,"19202b",1.9f);
        Stroke("209 77 L230 77 M324 77 L345 77 M242 143 L312 143","7697a4b8",1.4f);
        Metal(face,247,22,319,139,"929aa7 .14:a3a9b5 .28:b1b6c0 .45:dddfe4 .52:e5e6ea .66:bfc4cc .83:e3e6ee .97:f0f3f7 f6f9fc");
        Stroke(face,"545e6d",1.6f);
        Stroke("207 69 L275 15 Q276 14 278 15 L345 68","b4f9fbff",2.3f);
        Stroke("210 70 L239 70 239 134 M317 70 L345 70","b8ffffff",1.55f);
        Stroke("315 73 L315 134 313 136 240 136","969298a5",2);
        Stroke("245 134 L309 134","7effffff",1.5f);
        Stroke("236 74 L236 90 M319 74 L319 90","a8232b37",1.6f);
    }
    static void Stop() {
        const string back="334 209 L367 168 420 159 Q426 159 430 163 L474 202 Q477 205 477 210 L477 257 Q477 262 473 266 L436 302 Q432 306 426 306 L373 306 334 269 Z";
        const string bevel="332 211 Q332 208 335 205 L368 165 Q371 161 375 161 L419 159 Q423 159 426 163 L462 199 Q465 202 465 207 L465 255 Q465 259 462 263 L420 304 369 304 Q365 304 362 301 L332 264 Z";
        const string rim="339 209 L373 173 418 169 454 205 454 256 414 295 370 295 339 262 Z";
        const string well="348 212 L376 181 415 178 445 208 445 252 411 286 375 286 348 259 Z";
        const string core="350 216 L380 185 411 182 440 210 440 249 408 282 377 282 350 257 Z";
        Metal(back,445,177,425,305,"9da4ac 424b59 252c35 323a46 171e26");
        Stroke(back,"171e27",2.3f);
        Metal(bevel,335,189,451,270,"707a88 .2:939ba7 .46:949aa5 .62:f0f2f8 .78:fffefd .9:adb5bf 77808d");
        Stroke(bevel,"465263",1.6f);
        Stroke("334 210 L373 164 422 161 458 198","9feff3ff",1.9f);
        Fill(rim,"f7f9fa");
        Stroke(rim,"b8c2c8ce",1.7f);
        Metal(well,365,192,437,268,"707b89 b8bec5 fdfdfc b6bec9 77818b");
        Stroke(well,"a9707986",1.5f);
        Metal(core,358,181,438,279,"8a929f .28:a4aab4 .44:b5bac4 .58:d5d9e0 .75:f7f9fc .9:e4e8eb e7ebf0");
        Stroke("377 282 L408 282 440 249 440 211","d1f6f7fb",1.75f);
        Stroke("349 214 L378 183 412 180 443 209","9268707c",2.1f);
        Stroke("367 302 L419 302 462 259","ccdee3ea",1.6f);
        Stroke("468 209 L468 255 425 300","85434d59",1.5f);
    }
    static void Torch() {
        // Thin braided cable turns behind the lamp and disappears at the
        // bottom of the original tile. Its width tapers toward the cut.
        const string lead="337 344 C376 320 392 351 387 384 C381 421 318 449 296 506";
        Stroke(lead,"97090f17",4.4f);
        Stroke("336 344 C369 323 392 343 387 383 C379 416 336 441 319 467","151d26",6.4f);
        Stroke("341 340 C374 324 390 349 386 383 C380 420 317 449 296 506","44505c",2.3f);
        Stroke("351 336 C374 329 386 349 387 369","7a8491",3.3f);
        Stroke("358 335 C367 334 374 337 378 341","dde1e6",1.9f);
        Stroke("386 375 C385 401 361 423 347 437","2a333f",1.2f);
        const string mount="208 440 L226 416 270 401 298 420 299 433 263 451 249 449 229 443 Z";
        Metal(mount,245,413,255,454,"28313d 080c12 202a36 505966 1f2732 090e15");
        Stroke(mount,"091119",2.7f);
        Fill("233 434 L270 413 293 419 255 441 Z","070c13");
        Stroke("238 435 L255 441 294 421","69717b",1.7f);
        Stroke("260 449 L295 430","121a23",2.3f);
        const string rear="250 356 L307 335 Q320 329 330 334 C350 343 352 372 336 382 L280 410 Z";
        Metal(rear,298,333,321,389,"2c3540 .1:6e7988 .18:9eabb6 .3:525e6b .46:35414d .58:232c39 .8:4b5662 202a34");
        Stroke(rear,"171e28",2.2f);
        Stroke("294 341 L313 334 Q325 330 335 339","6a7785",2.5f);
        Fill("282 353 Q304 335 325 338 Q330 339 326 343 L298 355 Z","809da9b6");
        Stroke("296 344 L307 340","cddaebf6",3.5f);
        Fill("314 367 L335 356 335 362 316 376 Z","727f89");
        Stroke("318 370 L332 362","7c9fa7ad",2);
        Stroke("339 346 Q350 365 339 377","111825",2.6f);
        Stroke("336 347 L349 341","17212a",11.5f);
        Stroke("336 344 L349 338","5f6872",5);
        Stroke("340 342 L346 339","e1e6ee",2.3f);
        const string collar="231 374 Q230 366 239 360 L266 345 C291 335 323 382 299 404 L273 419 Q267 422 262 419 Z";
        Metal(collar,257,350,291,414,"252e37 .19:0e141e .42:0d131d .65:182231 .78:242f3b .95:0b1018 34404a");
        Stroke(collar,"060a0f",2.8f);
        Stroke("252 356 C268 341 310 383 289 408","2f3b48",2.9f);
        Stroke("257 354 Q269 353 278 364","576474",1.3f);
        Stroke("282 380 Q298 406 271 415","505c69",2.1f);
        Stroke("271 347 Q289 344 303 373","33414e",1.6f);
        const string barrel="170 401 L239 365 Q254 358 268 372 C280 384 281 408 269 414 L200 451 Z";
        Metal(barrel,206,383,232,436,"222e3b .08:53606d .16:8a959f .28:646f7b .43:313e4a .56:283440 .67:697782 .79:444f5a .92:131c26 1f2b36");
        Stroke(barrel,"16202a",2.5f);
        Stroke("197 391 L241 368 Q255 364 263 374","a585929e",1.9f);
        Fill("215 383 L249 370 Q260 370 261 377 L226 397 Z","61707e");
        Metal("222 384 L247 373 Q256 372 256 376 L229 391 Z",238,375,242,391,"5c6872 ddecf0f5 9fa7b0");
        Stroke("227 386 L244 378","cbffffff",2.5f);
        Fill("238 405 L268 390 Q272 393 269 400 L243 413 Z","8fa5b1bd");
        Stroke("244 408 L261 399","cee3ebef",3.2f);
        Stroke("205 407 L220 400 M211 416 L228 407","283240",2.8f);
        Stroke("231 421 L264 404","5f778490",1.4f);
        Stroke("199 388 Q222 386 228 412 M196 391 Q214 391 220 408","89909aa6",2.2f);
        const string bezel="160 418 Q160 405 172 400 L186 394 Q198 390 208 401 C220 413 221 435 209 444 L196 452 Q182 458 169 446 Q158 432 160 418 Z";
        Metal(bezel,183,394,197,451,"26313c .12:7c8893 .24:36434e .38:0f1721 .6:374451 .76:17202b 26323e");
        Stroke(bezel,"141b22",2.4f);
        Stroke("177 403 Q183 396 196 398","9cbbc5cf",3.2f);
        Stroke("207 411 Q215 421 211 432","737f8b",3.6f);
        Stroke("205 414 L207 420 M197 402 L201 403","a0bcc2cb",1.7f);
        var state=g.Save();
        g.TranslateTransform(183,428);
        g.RotateTransform(-23);
        Oval(-19,-28,38,56,"16202a");
        Oval(-16.5f,-25,33,50,"424b58");
        Oval(-16,-23,32,47,"202e39");
        Oval(-13.5f,-20,27,40,"101822");
        Oval(-12,-19,24,38,"89929e");
        Oval(-10,-16,21,34,"bcc3cd");
        Oval(-7,-12,16,27,"dce2e8");
        Fill("-8 5 Q1 8 7 -13 C15 9 2 25 -8 12 Z","fffefd");
        Stroke("-8 1 Q-9 -10 -4 -13","f6fbfd",3.2f);
        Stroke("-12 -16 Q-6 -23 2 -21","788897",1.6f);
        g.Restore(state);
    }
    // The pair is one icon. Light comes from high left on both masks, the
    // outstretched forearm and the near knee. Leave space between the men.
    static void LowGuard() {
        const string leg="76 277 Q70 284 57 290 L45 302 Q44 306 52 312 L66 324 Q74 328 91 327 L111 328 113 323 Q114 320 107 317 L103 311 Q122 308 126 297 L123 273 Z";
        Metal(leg,61,287,100,320,"88929f .16:475363 .62:26313d .86:0d141e 374455");
        Stroke(leg,"0b1017",2.5f);
        Stroke("46 303 Q57 292 69 290 M54 307 L63 317 M93 324 L110 325","8597a1aa",2.7f);
        Fill("66 299 L81 291 86 315 69 327 63 319 Z","111c28");
        Fill("48 302 L69 286 81 288 65 295 Z","a3aeba");
        Stroke("54 299 L66 291","f4f7fc",2.4f);
        const string back="82 220 Q88 211 102 217 L113 221 123 241 Q129 247 128 257 L128 275 129 293 Q128 302 120 305 L86 289 75 254 Z";
        Metal(back,84,256,132,260,"334251 .25:101a25 .6:1b2532 .7:303a47 .87:354050 151f27");
        Stroke(back,"0b1017",2.3f);
        Fill("97 249 L121 243 121 251 98 264 86 254 Z","0c131d");
        Stroke("119 249 L118 265 M125 259 L121 278","505c6b",3);
        Stroke("97 256 L120 245 M122 267 L127 269","858493a3",1.3f);
        Fill("94 267 L118 271 117 287 105 297 93 284 Z","46515f");
        Stroke("100 267 L118 275 110 288 100 284","1b222d",3.1f);
        Stroke("101 272 L114 277","76828d",3.4f);
        Stroke("100 271 L112 276","c8d0d5",1.2f);
        Fill("75 263 Q70 267 70 282 L67 320 Q67 328 75 329 L89 328 Q96 328 97 322 L106 288 Q104 272 99 266 Z","10151e");
        Metal("78 266 L97 269 Q99 284 102 290 L94 317 Q92 327 85 327 L73 327 Q68 325 69 320 L72 291 Z",
              69,288,101,292,"929ba6 .19:edf0f5 .42:ccd3dc .71:717d8c 1a2532");
        Stroke("69 320 L74 291 M77 324 L84 325","dce4ef",2.2f);
        Stroke("97 292 L89 318","59626d",1.8f);
        Fill("82 293 L95 296 91 313 78 313 Z","469aaab7");
        Stroke("79 293 L94 296 M77 300 L91 303","939eab",1.8f);
        Stroke("80 317 L87 316","747f8c",2.2f);
        const string cap="72 261 Q77 253 87 254 Q97 254 98 264 L95 273 Q90 281 85 282 L75 280 Q70 275 72 261 Z";
        Metal(cap,71,262,97,273,"8f9aa8 e7edf2 e2e6ee 959daa 313d4a 141e2e");
        Stroke(cap,"1b222e",2);
        Stroke("74 264 L82 257 90 257","f9fcff",2.4f);
        Fill("80 270 L83 263 87 262 87 268 83 272 Z","898794a0");
        Stroke("76 279 L84 282 95 277","222c3a",3.2f);
        // Rolled collar behind the mask and segmented upper arm.
        Fill("65 227 L78 208 95 205 105 215 107 225 90 244 73 242 Z","0b131e");
        Metal("86 222 L101 215 Q113 211 119 224 L120 234 Q115 244 102 248 L88 242 Z",
              90,218,108,244,"c1cad4 707a86 1d2836 0b1421 243140");
        Stroke("90 223 L102 217 111 218 117 224 M100 245 L116 237","96b0becb",2);
        Stroke("99 223 L103 232 109 235 116 232","192432",3.5f);
        Fill("104 220 L112 220 117 229 111 233 106 230 Z","060a12");
        Stroke("106 222 L109 227","667282",2.6f);
        Stroke("91 234 L94 240 M100 231 L104 239","3b4454",2.4f);
        // Peaked full face plate. It faces left, toward the raised weapon.
        const string mask="68 209 Q71 201 78 201 Q87 201 91 210 L91 217 87 227 81 233 71 231 68 224 Z";
        Metal(mask,66,214,92,218,"adb8c6 .18:f6f7fa .46:d4dbe3 .66:85919f .93:3c4655 151e2b");
        Stroke(mask,"202938",1.9f);
        Fill("68 215 L73 214 81 215 84 219 80 220 76 218 70 218 Z","080f17");
        Fill("69 220 L75 218 80 222 80 229 72 228 68 224 Z","9faab5");
        Stroke("72 221 L77 223 M72 224 L77 226","515e69",1.6f);
        Stroke("69 211 L74 204 79 203 M69 221 L70 225","f7faff",1.7f);
        Fill("85 214 L89 211 90 219 85 225 Z","475363");
        Stroke("80 230 L85 226 87 219","131c28",1.7f);
        // Weapon, both hands and the extended pale arm guard.
        Fill("66 238 Q73 234 86 239 Q88 245 81 251 L64 263 54 261 Q49 259 46 253 L38 244 42 233 Z","0c121c");
        Stroke("42 245 L48 240 M53 251 L54 256 M59 250 L61 257","9ca9b9",3.1f);
        const string gun="22 205 L26 204 32 207 34 205 41 209 39 212 60 221 65 228 59 237 56 246 49 243 49 237 31 228 29 224 22 221 Z";
        Metal(gun,33,207,24,225,"808c98 .3:353f4d .65:1d2732 080f17");
        Stroke(gun,"09111a",2);
        Stroke("24 206 L59 223 M41 223 L53 229","85919e",1.8f);
        Stroke("41 213 L57 221","c0c9d0",1.3f);
        Stroke("26 214 L30 216 M34 216 L40 220 M52 223 L58 226","091118",2.3f);
        Fill("21 211 L26 212 27 219 21 217 Z","090c13");
        const string hand="26 224 Q29 218 38 220 L47 222 66 231 L82 231 Q90 237 80 244 L65 247 46 236 30 233 Q24 231 26 224 Z";
        Metal(hand,50,222,44,240,"8495a4 .21:edf3fa .45:f4f6fa .67:b9c3cf 414e5d");
        Stroke(hand,"17212d",1.65f);
        Stroke("29 226 Q31 221 39 223 L57 232","f6fbff",2);
        Stroke("29 229 L34 229 M33 232 L39 232 M46 226 L42 233 M50 229 L47 235","76818d",1.5f);
        Fill("58 229 L76 231 82 229 86 234 82 242 64 244 Z","70919dac");
        Stroke("59 229 L62 241 M69 232 L77 233","d6dbe2",1.8f);
        Stroke("82 233 L84 237 Q83 243 74 245","44505c",1.9f);
    }
    static void HighGuard() {
        // The bent far leg and the straps are visible below the right arm.
        Fill("158 215 L200 218 Q221 231 211 254 L214 275 204 288 192 290 182 277 162 261 Z","111c27");
        Metal("178 228 L203 231 213 244 209 260 195 254 Z",179,244,216,239,"15202b 4a5664 939daa b0b6bf 586473");
        Stroke("199 235 L207 243 209 254","d1d6dc",2);
        Stroke("187 246 L208 259 M190 253 L210 266","0c131d",3.5f);
        Fill("197 262 L209 265 214 273 204 283 195 279 190 270 Z","45505e");
        Stroke("195 266 L203 272 209 268","76808c",2.4f);
        Stroke("194 273 L201 279 M196 286 L186 300","1c2732",3.4f);
        const string leg="160 214 L186 232 Q190 243 183 263 L179 285 Q178 294 169 308 L160 324 Q158 329 149 329 L137 327 Q132 323 139 304 L151 285 Q147 264 149 246 Z";
        Metal(leg,143,263,183,268,"bfc5cf .22:a7b4c0 .41:475564 .62:242e3a .87:1c2430 090e16");
        Stroke(leg,"0b131e",2.2f);
        Fill("150 245 L157 221 176 233 181 246 178 261 Z","212b37");
        Stroke("155 239 L159 226 M178 251 L174 277 M147 284 L161 288 175 284","0d1722",3);
        Metal("149 247 Q153 239 163 242 L172 249 170 278 159 288 151 283 Z",146,259,173,263,
              "818e9c .18:e5eaf2 .39:d0d7df .68:77818c 333e4b");
        Stroke("151 250 L155 244 161 245 M152 259 L152 276","f5f8fc",2.4f);
        Stroke("158 255 L169 255 M156 263 L168 263 M157 271 L167 271","465465",3.7f);
        Stroke("158 258 L168 257 M156 266 L167 265 M157 274 L166 273","d5dce2",1.3f);
        Metal("151 286 L166 290 160 307 147 326 136 326 Q134 316 146 294 Z",
              137,301,160,313,"838f9f .14:dce1e9 .48:b4bfcd .73:5e6977 1c2936");
        Stroke("148 291 L138 312 M143 307 L151 300","d9e3ed",2.5f);
        Stroke("168 289 L158 310 150 322 M147 284 L168 290","233241",2);
        Stroke("151 288 L160 291","8a95a4",2);
        const string vest="154 172 L175 162 194 161 209 167 Q217 176 218 191 L210 210 203 227 187 237 155 223 149 206 138 194 Z";
        Metal(vest,143,185,211,213,"828d9d .23:555f6e .52:283442 .85:101720 1e2b3a");
        Stroke(vest,"0a111c",2.6f);
        Fill("161 178 L180 173 198 180 201 201 183 210 157 201 Z","303b48");
        Stroke("158 180 L180 176 196 182 M168 186 L188 189 M165 192 L187 195","576374",2.1f);
        Stroke("156 211 L178 224 M164 228 L168 220 M178 235 L182 227","0d1520",3);
        // Shoulder bells pick up a single long highlight.
        Metal("194 166 Q203 160 211 170 L218 184 216 201 205 198 202 184 186 177 Z",
              212,166,200,196,"86929e 505f6e 303d4a 141e2a 090f19");
        Stroke("194 167 Q206 164 212 176 L216 184","808d9b",1.8f);
        Fill("208 192 L218 186 229 206 Q234 217 224 227 L201 232 194 219 210 211 Z","090e15");
        Stroke("218 196 L225 207 M221 217 L223 222","233241",2);
        // Raised collar, faceted mask and dark eye line facing the same side.
        Fill("169 156 L193 148 200 171 189 181 169 174 163 165 Z","0c151e");
        const string mask="169 148 Q172 137 182 138 Q194 140 194 151 L192 163 185 170 176 168 169 161 Z";
        Metal(mask,169,152,194,153,"6c7988 .18:d5dde7 .36:bac5cf .56:8d97a4 .72:52606e 202935");
        Stroke(mask,"131d27",2);
        Fill("174 142 L182 140 181 148 173 152 170 150 Z","cad7e4");
        Stroke("170 148 Q174 140 182 141","e8edf5",1.9f);
        Fill("168 151 L174 151 177 153 184 151 190 154 187 158 180 157 177 155 174 158 169 156 Z","090d14");
        Fill("176 156 L184 160 183 166 177 167 171 164 171 160 Z","81909c");
        Stroke("176 156 L174 162 177 166","dee4ea",2.3f);
        Stroke("181 161 L185 162 M180 164 L184 165 M188 159 L189 163","394553",1.4f);
        Fill("189 147 L194 149 194 158 190 156 Z","303e4d");
        Stroke("166 163 L175 170 190 174","52606e",2.4f);
        const string arm="134 187 L146 173 Q155 164 165 171 L173 180 169 196 157 205 139 201 132 195 Z";
        Metal(arm,139,177,163,198,"8190a3 .18:d3dbe5 .36:9aa7b5 .61:556575 .84:253140 0f1926");
        Stroke("136 184 L147 172 Q153 166 163 170 M140 188 L149 180","e8edf5",2.6f);
        Stroke("161 174 L155 185 164 190 M155 192 L166 196","394859",3.2f);
        Stroke("137 188 L153 188 M166 174 L168 180","728191",1.8f);
        // Keep the low ready rifle as a long, slender diagonal.
        Fill("150 185 L171 194 177 190 184 193 186 190 202 199 202 203 225 216 222 221 199 210 193 212 191 225 184 222 182 211 156 200 Z","0b131c");
        Stroke("153 188 L173 197 181 194 202 205 220 215","435262",2.5f);
        Stroke("177 198 L193 207 M196 206 L217 217","273544",1.9f);
        Stroke("219 218 L246 234","900c131a",2.1f);
        Stroke("220 217 L242 230","a6344351",1.0f);
        Fill("236 224 L242 227 241 232 237 230 Z","9f19232d");
        Stroke("187 196 L192 193 198 196 M200 209 L205 211","455568",1.8f);
        const string hand="133 188 Q146 188 155 195 L175 208 186 212 Q195 213 199 222 L194 230 182 227 172 222 155 215 136 205 Q129 200 133 188 Z";
        Metal(hand,167,197,156,218,"516070 .25:9ca9b9 .46:f3f5f7 .66:d4dbe3 .87:697684 1a2432");
        Stroke(hand,"16212e",1.75f);
        Stroke("134 193 Q142 191 157 202 L176 213","f8fbff",2.4f);
        Stroke("161 202 L156 212 M168 208 L164 216 M179 211 L175 221","6c7988",2);
        Fill("180 211 L189 213 199 220 194 228 184 226 179 221 Z","b2bcca");
        Stroke("185 213 L194 219 M182 216 L192 224 M181 220 L188 225","737e8b",1.75f);
        Stroke("195 215 L198 220 M200 216 L201 221","576576",2.2f);
    }
    static double Sat(double t){return Math.Max(0,Math.Min(1,t));}
    static byte ByteOf(double x){return (byte)Math.Max(0,Math.Min(255,(int)Math.Round(x)));}
    // Four pieces of the same steel dial. Positive values are inside.
    static double Dial(double x,double y){
        double r=Math.Sqrt(x*x+y*y);
        double slot=(Math.Abs(Math.Abs(x)-Math.Abs(y))-11.15)*0.707106781187;
        return Math.Min(slot,Math.Min(192.55-r,r-43.7));
    }
    static byte[] Rim() {
        var a=new byte[size*size*4];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            double x0=x-255.5,y0=y-255.5;
            double r=Math.Sqrt(x0*x0+y0*y0);
            double d=Dial(x0,y0);
            double m=Math.Max(Math.Abs(x0),Math.Abs(y0))-123;
            double n=Math.Min(Math.Abs(x0),Math.Abs(y0));
            double fill=Math.Exp(-(m*m/.94+n*n)*.000156);
            double nx=(Dial(x0+1,y0)-Dial(x0-1,y0))*.5;
            double ny=(Dial(x0,y0+1)-Dial(x0,y0-1))*.5;
            double light=Sat(ny-.14*nx);
            double spec=Math.Pow(light,6)*Sat(1-Math.Abs(d-2.3)*.33);
            spec+=.31*Math.Pow(light,3)*Sat(1-Math.Abs(d-1.6)*.55)*Math.Pow(Math.Cos(.037*x0),6);
            double dir=Sat(-ny+.17*nx)*Sat(1-Math.Abs(d-8)*.63);
            double falloff=Sat((d-5.3)/5.7);
            double fac=falloff*falloff*(3-2*falloff);
            double rim=fac*(1-.1*Sat((12-d)/3));
            double red=6+spec*125+dir*31+rim*(24+36*fill);
            double green=7+spec*126+dir*32+rim*(34+37*fill);
            double blue=11+spec*132+dir*38+rim*(44+39*fill);
            double alpha=Sat(.5+d);
            int k=(y*size+x)*4;
            if(alpha>0) {
                a[k]=ByteOf(red);a[k+1]=ByteOf(green);a[k+2]=ByteOf(blue);a[k+3]=ByteOf(255*alpha);
            }
        }
        return a;
    }
    static byte[] Symbols(){
        int side=size*oversample;
        using(var b=new Bitmap(side,side,PixelFormat.Format32bppPArgb)){
            using(g=Graphics.FromImage(b)){
                g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;
                g.CompositingQuality=CompositingQuality.HighQuality;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.ScaleTransform(oversample,oversample);
                Arrow();Stop();Torch();LowGuard();HighGuard();
            }
            var buf=new byte[side*side*4];
            var r=b.LockBits(new Rectangle(0,0,side,side),ImageLockMode.ReadOnly,b.PixelFormat);
            if(r.Stride!=side*4)throw new Exception("ARGB layout");
            Marshal.Copy(r.Scan0,buf,0,buf.Length);b.UnlockBits(r);
            var pixels=new byte[size*size*4];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                int a=0,red=0,green=0,blue=0;
                for(int j=0;j<oversample;j++)for(int i=0;i<oversample;i++){
                    int k=((y*oversample+j)*side+x*oversample+i)*4;
                    blue+=buf[k];green+=buf[k+1];red+=buf[k+2];a+=buf[k+3];
                }
                int t=(y*size+x)*4;
                if(a>0){
                    pixels[t]=ByteOf(red*255.0/a);pixels[t+1]=ByteOf(green*255.0/a);
                    pixels[t+2]=ByteOf(blue*255.0/a);pixels[t+3]=ByteOf(a/(double)(oversample*oversample));
                }
            }
            return pixels;
        }
    }
    static void Blur(float[] src,float[] dst,int radius,bool vertical) {
        int step=vertical?size:1;
        for(int j=0;j<size;j++){
            int t=(vertical?j:j*size)-radius*step; double sum=0;
            for(int x=-radius;x<size;++x,t+=step){
                if(x+radius<size)sum+=src[t+radius*step];
                if(x>radius)sum-=src[t-(radius+1)*step];
                if(x>=0)dst[t]=(float)(sum/(1+2*radius));
            }
        }
    }
    static float[] Soften(byte[] src,int radius){
        float[] s=new float[size*size],d=new float[s.Length];
        for(int i=0;i<s.Length;i++)s[i]=src[i*4+3]/255f;
        for(int k=0;k<3;k++){
            Blur(s,d,radius,false);
            Blur(d,s,radius,true);
        }
        return s;
    }
    static void Shadow(byte[] a,bool back){
        var contact=Soften(a,back?4:3);
        var spread=Soften(a,back?14:9);
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            int k=(y*size+x)*4;
            if(a[k+3]==255)continue;
            double o=a[k+3]/255.0;
            double d=(back?.54:.49)*contact[Math.Max(0,y-3)*size+Math.Max(0,x-1)]+
                     .43*spread[Math.Max(0,y-8)*size+Math.Max(0,x-4)];
            if(!back && x>255 && y>466) { double tail=1-.74*Sat((y-466)/38.0); o*=tail;d*=tail; }
            double shade=o+(1-o)*Sat(d);
            if(shade<.5/255.0)continue;
            for(int i=0;i<3;i++)a[k+i]=ByteOf(a[k+i]*o/shade);
            a[k+3]=ByteOf(255*shade);
        }
    }
    static byte[] Half(byte[] a,int n){
        int w=n/2;
        var dest=new byte[w*w*4];
        for(int y=0;y<w;y++)for(int x=0;x<w;x++){
            int r=0,g0=0,b=0,s=0;
            for(int v=0;v<2;v++)for(int u=0;u<2;u++){
                int k=((2*y+v)*n+2*x+u)*4;
                int t=a[k+3];
                r+=t*a[k];g0+=t*a[k+1];b+=t*a[k+2];s+=t;
            }
            int q=(y*w+x)*4;
            if(s>0) {
                dest[q]=(byte)((r+s/2)/s);dest[q+1]=(byte)((g0+s/2)/s);
                dest[q+2]=(byte)((b+s/2)/s);dest[q+3]=(byte)((s+2)/4);
            }
        }
        return dest;
    }
    static void Dump(string file,byte[] pixels){
        using(var b=new Bitmap(size,size,PixelFormat.Format32bppArgb)){
            byte[] bgra=(byte[])pixels.Clone();
            for(int i=0;i<bgra.Length;i+=4){bgra[i]=pixels[i+2];bgra[i+2]=pixels[i];}
            var data=b.LockBits(new Rectangle(0,0,size,size),ImageLockMode.WriteOnly,b.PixelFormat);
            Marshal.Copy(bgra,0,data.Scan0,bgra.Length);
            b.UnlockBits(data);
            b.Save(file,ImageFormat.Png);
        }
    }
    static void Main(string[] args){
        if(args.Length<1 || args.Length>2)throw new ArgumentException("expected target path and optional test folder");
        using(var stream=new MemoryStream()){
            foreach(bool bg in new[]{false,true}){
                byte[] p=bg?Rim():Symbols();
                Shadow(p,bg);
                if(args.Length==2)Dump(Path.Combine(args[1],bg?"orders-rim.png":"orders-badge.png"),p);
                for(int n=size;n>=128;n/=2){
                    stream.Write(p,0,p.Length);
                    if(n>128)p=Half(p,n);
                }
            }
            if(stream.Length!=2*4*(512*512+256*256+128*128))throw new Exception("atlas bounds");
            File.WriteAllBytes(args[0],stream.ToArray());
        }
    }
}
