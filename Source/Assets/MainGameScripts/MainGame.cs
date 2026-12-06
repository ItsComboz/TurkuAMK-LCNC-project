using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MainGame : MonoBehaviour
{
    private P2PSession p2p;

    [SerializeField] private Button createOfferButton;
    [SerializeField] private Button acceptOfferButton;
    [SerializeField] private Button acceptAnswerButton;
    [SerializeField] private Button sendButton;

    [SerializeField] private TMP_InputField offerInput;
    [SerializeField] private TMP_InputField answerInput;
    [SerializeField] private TMP_InputField messageInput;

    void Start()
    {
        p2p = GetComponent<P2PSession>();

        createOfferButton.onClick.AddListener(async () =>
        {
            offerInput.text = await p2p.CreateOffer();
        });

        acceptOfferButton.onClick.AddListener(async () =>
        {
            answerInput.text = await p2p.AcceptOffer(offerInput.text);
        });

        acceptAnswerButton.onClick.AddListener(async () =>
        {
            await p2p.AcceptAnswer(answerInput.text);
        });

        sendButton.onClick.AddListener(() =>
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(messageInput.text);
            p2p.Send(bytes);
        });

        p2p.Message += bytes =>
        {
            var message = System.Text.Encoding.UTF8.GetString(bytes);
            Debug.Log("Received: " + message);
        };
    }
}
