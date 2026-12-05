# 08-11-2026

- Generate Slab Mihail default frames over multiple (feels like thousands) of rounds of prompting ChatGPT. Do the usual Canva picks and Zopfli optimization. Over generating many of these frames it has become clear AI image generation has a hard time understanding how things should look or what instructions to make changes mean even if the reasoning model seems to understand it perfectly. Some times a simple instruction works sometimes context switchin or making a clip and attach mock of what it should look like does the trick.

- Use Codex to attach the default frames to the curren script/prefab as a static model.

# 03-12-2026

- Generated new default frames for Mihail using ChatGPT, very difficult to get mihails weapon look correct using image generation. The rebars point to weird directions or the concrete piece looks wrong etc.

- Generated death frames using ChatGPT, this is usually easier it is enough to give the default frame of a direction and ask it to make a death animation. Sometimes you have to correct but a few times max does the job.

- Generated walk frames using ChatGPT, this is hard as usual. The image generation model has a hard time understanding when walking for every other step one foot moves forward and for every other the other one moves forward. The solution is to generate more and more frames until there are all the positions you want by chance and then pick the best ones. Instructing the model does not really help it just repeats the same mistakes or does something weird.

- Generated attack frames using ChatGPT. This is super hard the model does some very random stuff when you get a few good ones there is always missing frames in between that are really hard to get the model to autofill no matter the prompt or context.


# 04-12-2026

- Generated slab mihail ultimate attack frames using ChatGPT. Here it generating frames for some directions was easier tan others, but over the image generation model has diffculties understanding how to place the weapon in different scenarios which is overall the biggest pain point in all of the generations I guess.

- Overall Codex (possibly other agentic models as well) seem to undestand the requirements pretty well and can fix even quite bad and different looking frames into something decent looking. The agent also is able to generate frames to "missing" spots of a sprite sheet.